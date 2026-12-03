using System.IO;
namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>
/// Shared by every connection that is a byte stream (TCP, shell via ConPTY, serial port). Reads on a background task
/// and writes through the stream. The stream is owned here and closed on dispose.
/// </summary>
public sealed class StreamTerminalConnection : ITerminalConnection
{
    private const int ReadBufferSize = 4096;

    private readonly Stream _stream;
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _reader;
    private readonly byte[] _buffer = new byte[ReadBufferSize];
    private int _closed;

    public StreamTerminalConnection(string kind, Stream stream)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(stream);
        Kind = kind;
        _stream = stream;
    }

    public string Kind { get; }

    public event Action<ReadOnlyMemory<byte>>? DataReceived;

    public event Action<string?>? Closed;

    public void Start()
    {
        _reader ??= Task.Run(ReadLoopAsync);
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        await _stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _closed, 1);
        await _cancellation.CancelAsync().ConfigureAwait(false);
        _stream.Dispose();
        try
        {
            if (_reader is not null)
            {
                await _reader.ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Expected while the reader is cancelled.
        }

        _cancellation.Dispose();
    }

    private async Task ReadLoopAsync()
    {
        string? reason = null;
        try
        {
            while (true)
            {
                int count = await _stream.ReadAsync(_buffer, _cancellation.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                DataReceived?.Invoke(_buffer.AsMemory(0, count));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reason = ex.Message;
        }

        if (Volatile.Read(ref _closed) == 0)
        {
            Closed?.Invoke(reason);
        }
    }
}
