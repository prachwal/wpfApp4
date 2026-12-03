namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>Echoes every byte sent straight back. In-process, no socket, no process.</summary>
public sealed class LoopbackConnection : ITerminalConnection
{
    public string Kind => "loopback";

    public event Action<ReadOnlyMemory<byte>>? DataReceived;

    public event Action<string?>? Closed
    {
        add { }
        remove { }
    }

    public void Start()
    {
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DataReceived?.Invoke(data);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
