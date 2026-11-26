using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed partial class SingleInstanceService : ISingleInstanceService
{
    private readonly string _mutexName;
    private readonly string _pipeName;
    private readonly ILogger<SingleInstanceService> _logger;
    private Mutex? _mutex;
    private bool _ownsMutex;
    private CancellationTokenSource? _listenerCts;
    private Task? _listenerTask;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public SingleInstanceService(ILogger<SingleInstanceService> logger)
        : this(logger, $"WpfApp4_{Environment.UserDomainName}_{Environment.UserName}")
    {
    }

    public SingleInstanceService(ILogger<SingleInstanceService> logger, string instanceKey)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceKey);

        _logger = logger;
        string sanitizedKey = SanitizeKey(instanceKey);
        _mutexName = $@"Local\WpfApp4_Mutex_{sanitizedKey}";
        _pipeName = $"WpfApp4_Pipe_{sanitizedKey}";
    }

    public bool IsPrimaryInstance => _ownsMutex;

    public event EventHandler<IReadOnlyList<string>>? SecondInstanceActivated;

    public bool TryAcquirePrimary(string[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(args);

        if (_mutex is not null)
        {
            return _ownsMutex;
        }

        _mutex = new Mutex(initiallyOwned: true, _mutexName, out bool createdNew);
        _ownsMutex = createdNew;

        if (createdNew)
        {
            LogPrimaryAcquired(_logger, _pipeName);
            return true;
        }

        _mutex.Dispose();
        _mutex = null;

        ForwardArgumentsToPrimary(args);
        return false;
    }

    public void StartListening()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_ownsMutex || _listenerTask is not null)
        {
            return;
        }

        _listenerCts = new CancellationTokenSource();
        _listenerTask = Task.Run(() => ListenLoopAsync(_listenerCts.Token));
    }

    private void ForwardArgumentsToPrimary(string[] args)
    {
        try
        {
            using NamedPipeClientStream client = new(".", _pipeName, PipeDirection.Out);
            client.Connect(timeout: 1500);

            string payload = JsonSerializer.Serialize(args);
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            LogForwardedToPrimary(_logger, args.Length);
        }
        catch (TimeoutException ex)
        {
            LogForwardFailed(_logger, ex);
        }
        catch (IOException ex)
        {
            LogForwardFailed(_logger, ex);
        }
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                NamedPipeServerStream server = new(
                    _pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await using (server.ConfigureAwait(false))
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                    using StreamReader reader = new(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    string payload = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);

                    string[] args = ParsePayload(payload);
                    SecondInstanceActivated?.Invoke(this, args);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException ex)
            {
                LogListenerError(_logger, ex);
            }
        }
    }

    private static string[] ParsePayload(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(payload) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string SanitizeKey(string key)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        StringBuilder builder = new(key.Length);
        foreach (char ch in key)
        {
            builder.Append(Array.IndexOf(invalid, ch) >= 0 || ch is '\\' or '/' ? '_' : ch);
        }

        return builder.ToString();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_listenerCts is not null)
        {
            try
            {
                _listenerCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }

            _listenerCts.Dispose();
            _listenerCts = null;
        }

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Mutex was not owned by the disposing thread.
                }
            }

            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Primary single-instance lock acquired (pipe '{PipeName}').")]
    private static partial void LogPrimaryAcquired(ILogger logger, string pipeName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Forwarded {ArgCount} argument(s) to primary instance.")]
    private static partial void LogForwardedToPrimary(ILogger logger, int argCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to forward arguments to primary instance.")]
    private static partial void LogForwardFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Single-instance pipe listener encountered an I/O error.")]
    private static partial void LogListenerError(ILogger logger, Exception exception);
}
