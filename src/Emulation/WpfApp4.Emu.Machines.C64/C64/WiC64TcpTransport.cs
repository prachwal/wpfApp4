using System.Net.Sockets;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Jedno połączenie TCP udostępniane poleceniom WiC64.</summary>
public sealed class WiC64TcpTransport(bool allowLocalTargets = false) : IDisposable
{
    private readonly object _gate = new();
    private Socket? _socket;

    public async Task<byte[]> OpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        Close();
        Socket socket = await WiC64HttpTransport.ConnectSocketAsync(host, port, allowLocalTargets, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                socket.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }
            _socket = socket;
        }
        return [];
    }

    public async Task<byte[]> WriteAsync(byte[] data, CancellationToken cancellationToken)
    {
        Socket socket;
        lock (_gate) socket = _socket ?? throw new IOException("TCP connection closed.");
        int offset = 0;
        while (offset < data.Length)
        {
            int sent = await socket.SendAsync(data.AsMemory(offset), SocketFlags.None, cancellationToken).ConfigureAwait(false);
            if (sent == 0) throw new IOException("TCP connection closed.");
            offset += sent;
        }
        return [];
    }

    public int Available()
    {
        lock (_gate)
        {
            Socket socket = _socket ?? throw new IOException("TCP connection closed.");
            int available = socket.Available;
            if (available == 0 && socket.Poll(0, SelectMode.SelectRead)) throw new IOException("TCP connection closed.");
            return Math.Min(available, 65535);
        }
    }

    public byte[] Read()
    {
        lock (_gate)
        {
            int available = Available();
            if (available == 0) return [];
            byte[] data = new byte[available];
            int count = _socket!.Receive(data);
            return data[..count];
        }
    }

    public void Close()
    {
        lock (_gate) { _socket?.Dispose(); _socket = null; }
    }

    public void Dispose() => Close();
}
