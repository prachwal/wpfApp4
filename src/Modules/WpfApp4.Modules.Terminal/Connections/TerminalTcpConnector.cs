using System.IO;
using System.Net.Sockets;

namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>Opens the byte stream of a TCP connection. The page calls it only after the user's consent and Connect.</summary>
public interface ITerminalTcpConnector
{
    Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken);
}

/// <summary>The real connector: a plain TCP socket (no TLS, no telnet negotiation).</summary>
public sealed class SocketTerminalTcpConnector : ITerminalTcpConnector
{
    public async Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
