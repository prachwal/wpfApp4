namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>
/// A byte pipe between the terminal and whatever is on the other end (loopback, TCP, shell, serial).
/// Implementations are created only by an explicit user action on the page or by the tests.
/// </summary>
public interface ITerminalConnection : IAsyncDisposable
{
    /// <summary>Short id shown in the status and returned by MCP: 'loopback', 'tcp', 'shell', 'serial'.</summary>
    string Kind { get; }

    /// <summary>Bytes from the far end. Raised on the thread that read them.</summary>
    event Action<ReadOnlyMemory<byte>>? DataReceived;

    /// <summary>The far end closed or failed; the reason is null for a normal close.</summary>
    event Action<string?>? Closed;

    /// <summary>Begins reading. Called by the session after it subscribed, so no byte is lost.</summary>
    void Start();

    ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
}
