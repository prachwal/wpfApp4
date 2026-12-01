using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>Hub NetSIO dla jednego lokalnego procesu FujiNet-PC.</summary>
internal sealed class NetSioHub : IAsyncDisposable
{
    private const byte Credit = 3;
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(30);
    private readonly UdpClient _socket;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<byte[]> _incoming = Channel.CreateBounded<byte[]>(Credit);
    private readonly object _gate = new();
    private readonly Task _receiver;
    private IPEndPoint? _client;
    private DateTime _lastSeen;
    private byte _sequence;
    private int _queued;
    private byte _clientCredit;
    private int _speed = StandardBaud;
    public const int StandardBaud = 19_200;

    public NetSioHub(int port = 9997)
    {
        _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
        Port = ((IPEndPoint)_socket.Client.LocalEndPoint!).Port;
        _receiver = ReceiveLoopAsync();
    }

    public int Port { get; }
    public bool Connected
    {
        get { lock (_gate) { ExpireClient(); return _client is not null; } }
    }

    public async ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken)
    {
        var packet = await _incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _queued--;
            GrantCredit();
        }
        return packet;
    }

    public bool TryReceive([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out byte[]? packet)
    {
        if (!_incoming.Reader.TryRead(out packet)) return false;
        lock (_gate)
        {
            _queued--;
            GrantCredit();
        }
        return true;
    }

    /// <summary>
    /// Tells FujiNet the rate of the bytes that follow: it garbles them when it differs from its own by more than 10%.
    /// A new client assumes the standard 19200.
    /// </summary>
    public bool SetSpeed(int baud)
    {
        lock (_gate)
        {
            if (baud == _speed) return true;
            var payload = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(payload, baud);
            if (!Send(0x80, payload)) return false;
            _speed = baud;
            return true;
        }
    }

    public void ClearIncoming()
    {
        lock (_gate)
        {
            while (_incoming.Reader.TryRead(out _)) _queued--;
            GrantCredit();
        }
    }

    public bool Send(byte type, ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            ExpireClient();
            if (_client is null) return false;
            var packet = new byte[payload.Length + 2];
            packet[0] = type;
            payload.CopyTo(packet.AsSpan(1));
            packet[^1] = _sequence++;
            _socket.Send(packet, packet.Length, _client);
            return true;
        }
    }

    private async Task ReceiveLoopAsync()
    {
        try
        {
            while (true)
            {
                UdpReceiveResult result;
                try { result = await _socket.ReceiveAsync(_stop.Token).ConfigureAwait(false); }
                // Windows: the ICMP "port unreachable" of an earlier send to a client that went away. The socket still works.
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
                if (result.Buffer.Length == 0) continue;
                lock (_gate) HandlePacket(result.RemoteEndPoint, result.Buffer);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested) { }
        finally { _incoming.Writer.TryComplete(); }
    }

    private void HandlePacket(IPEndPoint sender, byte[] packet)
    {
        ExpireClient();
        byte type = packet[0];
        if (type == 0xC2)
        {
            Reply(sender, 0xC3);
            return;
        }
        if (type == 0xC1 && (_client is null || _client.Equals(sender)))
        {
            while (_incoming.Reader.TryRead(out _)) _queued--;
            _client = sender;
            _lastSeen = DateTime.UtcNow;
            _clientCredit = Credit;
            _speed = StandardBaud;
            Reply(sender, 0xC7, Credit);
            return;
        }
        if (_client is null || !_client.Equals(sender)) return;
        _lastSeen = DateTime.UtcNow;
        if (type == 0xC0)
        {
            _client = null;
            while (_incoming.Reader.TryRead(out _)) _queued--;
            return;
        }
        if (type == 0xC4) { Reply(sender, 0xC5); return; }
        if (type == 0xC6 && packet.Length >= 2)
        {
            _clientCredit = packet[1];
            GrantCredit();
            return;
        }
        if (type >= 0xC0) return;
        if (_clientCredit > 0) _clientCredit--;
        if (_incoming.Writer.TryWrite(packet)) _queued++;
    }

    private void GrantCredit()
    {
        int available = Credit - _queued;
        if (_client is null || _clientCredit > 0 || available < 2) return;
        _clientCredit = (byte)available;
        Reply(_client, 0xC7, _clientCredit);
    }

    private void ExpireClient()
    {
        if (_client is not null && DateTime.UtcNow - _lastSeen >= ClientTimeout) _client = null;
    }

    private void Reply(IPEndPoint target, params byte[] packet) => _socket.Send(packet, packet.Length, target);

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _receiver.ConfigureAwait(false);
        _socket.Dispose();
        _stop.Dispose();
    }
}
