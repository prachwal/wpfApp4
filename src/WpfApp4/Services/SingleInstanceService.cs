using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed partial class SingleInstanceService : ISingleInstanceService
{
    private const int MaxPayloadBytes = 64 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ListenerErrorBackoff = TimeSpan.FromSeconds(1);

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
            using NamedPipeClientStream client = new(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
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
        catch (UnauthorizedAccessException ex)
        {
            // E.g. the primary instance runs at a different elevation level.
            LogForwardFailed(_logger, ex);
        }
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            bool failed = false;
            try
            {
                NamedPipeServerStream server = new(
                    _pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await using (server.ConfigureAwait(false))
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                    using CancellationTokenSource readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    readCts.CancelAfter(ReadTimeout);

                    string payload = await ReadBoundedPayloadAsync(server, MaxPayloadBytes, readCts.Token).ConfigureAwait(false);
                    string[] args = ParsePayload(payload);
                    SecondInstanceActivated?.Invoke(this, args);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException ex)
            {
                LogListenerError(_logger, ex);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogListenerError(_logger, ex);
                failed = true;
            }

            if (failed)
            {
                // Avoid a busy loop (and log flood) when the failure is persistent.
                await Task.Delay(ListenerErrorBackoff, cancellationToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private static async Task<string> ReadBoundedPayloadAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[Math.Min(4096, maxBytes)];
        using MemoryStream memory = new();

        while (true)
        {
            int remaining = maxBytes - (int)memory.Length;
            int toRead = Math.Min(buffer.Length, remaining + 1);
            int bytesRead = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                break;
            }

            if (memory.Length + bytesRead > maxBytes)
            {
                throw new InvalidDataException($"Single-instance payload exceeded the {maxBytes}-byte limit.");
            }

            memory.Write(buffer, 0, bytesRead);
        }

        if (memory.Length == 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length).TrimStart('\uFEFF');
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Single-instance pipe listener encountered an error.")]
    private static partial void LogListenerError(ILogger logger, Exception exception);
}
