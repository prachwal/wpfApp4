using System.Net;
using System.Net.Sockets;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>One of the four W5100 sockets, for the user interface and MCP.</summary>
public sealed record ZxW5100SocketStatus(int Index, string State, string? Remote);

/// <summary>
/// The WIZnet W5100 of the Spectranet as the firmware uses it (register layout: W5100 data sheet and the card's
/// rom/w5100_defs.inc): TCP client and UDP over Windows sockets, 2 KB buffers per socket. All calls come from the
/// emulation thread; nothing blocks, and <see cref="Poll"/> moves the data.
/// </summary>
/// <remarks>
/// The emulated machine reaches the network through this computer, so targets that <paramref name="isBlocked"/>
/// rejects are refused for every connection and datagram, as are broadcast and multicast. Nothing listens: LISTEN
/// fails, and a UDP socket takes datagrams only from addresses it has sent to (so DHCP cannot work; configure the
/// card with a static address). The card's own address, mask and gateway are only remembered.
/// ponytail: no IPRAW (so no ping), MACRAW or PPPoE, and the buffer size registers are ignored.
/// </remarks>
public sealed class ZxW5100(Func<IPAddress, bool> isBlocked) : IDisposable
{
    private const int BufferSize = 0x800;
    private const int CommonRegisters = 0x30;

    private const byte Closed = 0x00, Init = 0x13, SynSent = 0x15, Established = 0x17, CloseWait = 0x1C, Udp = 0x22;
    private const byte InterruptConnected = 0x01, InterruptDisconnected = 0x02, InterruptReceived = 0x04, InterruptTimeout = 0x08, InterruptSent = 0x10;

    private readonly byte[] _common = CreateCommon();
    private readonly Connection[] _sockets = [new(), new(), new(), new()];
    private readonly byte[] _datagram = new byte[65_536];

    public IReadOnlyList<ZxW5100SocketStatus> Sockets => [.. _sockets.Select(static (socket, index) => new ZxW5100SocketStatus(
        index, StateName(socket.State), socket.State is SynSent or Established or CloseWait or Udp && socket.Remote is { } remote ? remote.ToString() : null))];

    public byte Read(int address)
    {
        if (address == 0x15) // IR: one bit per socket with a pending interrupt
            return (byte)_sockets.Select(static (socket, index) => socket.Interrupt != 0 ? 1 << index : 0).Sum();
        if (address < CommonRegisters) return _common[address];
        if (address is >= 0x400 and < 0x800) return ReadSocket(_sockets[(address >> 8) - 4], address & 0xFF);
        if (address is >= 0x6000 and < 0x8000) return _sockets[(address - 0x6000) / BufferSize].Received[address & (BufferSize - 1)];
        if (address is >= 0x4000 and < 0x6000) return _sockets[(address - 0x4000) / BufferSize].Transmit[address & (BufferSize - 1)];
        return 0xFF;
    }

    public void Write(int address, byte value)
    {
        if (address == 0 && (value & 0x80) != 0) Reset();
        else if (address < CommonRegisters) _common[address] = value;
        else if (address is >= 0x400 and < 0x800) WriteSocket(_sockets[(address >> 8) - 4], address & 0xFF, value);
        else if (address is >= 0x4000 and < 0x6000) _sockets[(address - 0x4000) / BufferSize].Transmit[address & (BufferSize - 1)] = value;
    }

    public void Reset()
    {
        CreateCommon().CopyTo(_common, 0);
        foreach (Connection socket in _sockets) socket.Clear();
    }

    public void Dispose() => Reset();

    public void Poll()
    {
        foreach (Connection socket in _sockets)
        {
            if (socket.Host is null) continue;
            try
            {
                if (socket.State == SynSent) PollConnect(socket);
                else if (socket.State == Established)
                {
                    PollSend(socket);
                    PollTcpReceive(socket);
                }
                else if (socket.State == Udp) PollUdpReceive(socket);
            }
            catch (SocketException) { socket.Fail(ErrorInterrupt(socket)); }
        }
    }

    // A connection that was up ends with DISCON even when a reset ends it: the card's F_recv waits for RECV or DISCON
    // alone. TIMEOUT is for a connect or a send that gets nowhere.
    private static byte ErrorInterrupt(Connection socket) =>
        socket.State is Established or CloseWait ? InterruptDisconnected : InterruptTimeout;

    private static byte[] CreateCommon()
    {
        var registers = new byte[CommonRegisters];
        registers[0x1A] = registers[0x1B] = 0x55; // RMSR, TMSR: 2 KB each
        return registers;
    }

    private static byte ReadSocket(Connection socket, int register) => register switch
    {
        0x01 => 0, // CR: the command has been taken
        0x02 => socket.Interrupt,
        0x03 => socket.State,
        0x20 => High(BufferSize - (ushort)(socket.TransmitWrite - socket.TransmitRead)),
        0x21 => (byte)(BufferSize - (ushort)(socket.TransmitWrite - socket.TransmitRead)),
        0x22 => High(socket.TransmitRead),
        0x23 => (byte)socket.TransmitRead,
        0x24 => High(socket.TransmitWrite),
        0x25 => (byte)socket.TransmitWrite,
        0x26 => High(socket.ReceivedSize),
        0x27 => (byte)socket.ReceivedSize,
        0x28 => High(socket.ReceiveRead),
        0x29 => (byte)socket.ReceiveRead,
        _ => socket.Registers[register],
    };

    private static byte High(int value) => (byte)(value >> 8);

    private void WriteSocket(Connection socket, int register, byte value)
    {
        switch (register)
        {
            case 0x01: Command(socket, value); break;
            case 0x02: socket.Interrupt &= (byte)~value; break;
            case 0x24: socket.TransmitWrite = (ushort)((socket.TransmitWrite & 0x00FF) | value << 8); break;
            case 0x25: socket.TransmitWrite = (ushort)((socket.TransmitWrite & 0xFF00) | value); break;
            case 0x28: socket.ReceiveRead = (ushort)((socket.ReceiveRead & 0x00FF) | value << 8); break;
            case 0x29: socket.ReceiveRead = (ushort)((socket.ReceiveRead & 0xFF00) | value); break;
            case 0x03 or (>= 0x20 and <= 0x27): break; // read only
            default: socket.Registers[register] = value; break;
        }
    }

    private void Command(Connection socket, byte command)
    {
        try
        {
            switch (command)
            {
                case 0x01: Open(socket); break;
                case 0x02 when socket.State == Init: socket.Fail(InterruptTimeout); break; // LISTEN: nothing may listen
                case 0x04 when socket.State == Init: Connect(socket); break;
                case 0x08 when socket.State is Established or CloseWait: socket.Fail(InterruptDisconnected); break;
                case 0x10: socket.Close(); break;
                case 0x20 when socket.State == Udp: SendDatagram(socket); break;
                case 0x20 when socket.State is Established or CloseWait:
                    socket.Sending = true;
                    PollSend(socket);
                    break;
                case 0x40 when socket.State is Udp or Established or CloseWait:
                    socket.ReceivedSize -= (ushort)(socket.ReceiveRead - socket.ConsumedRead);
                    socket.ReceivedSize = Math.Max(0, socket.ReceivedSize);
                    socket.ConsumedRead = socket.ReceiveRead;
                    if (socket.ReceivedSize != 0) socket.Interrupt |= InterruptReceived;
                    break;
            }
        }
        catch (SocketException) { socket.Fail(ErrorInterrupt(socket)); }
    }

    private static void Open(Connection socket)
    {
        int mode = socket.Registers[0] & 0x0F;
        socket.Close();
        socket.ResetPointers();
        if (mode == 1)
        {
            socket.Host = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false };
            socket.State = Init;
        }
        else if (mode == 2)
        {
            // The guest's source port is not taken on this computer: that would open a port for others.
            socket.Host = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
            socket.Host.Bind(new IPEndPoint(IPAddress.Any, 0));
            socket.State = Udp;
        }
    }

    private bool IsAllowed(IPEndPoint target)
    {
        byte first = target.Address.GetAddressBytes()[0];
        return target.Port != 0 && first < 224 && !isBlocked(target.Address);
    }

    private static IPEndPoint Destination(Connection socket) =>
        new(new IPAddress(socket.Registers.AsSpan(0x0C, 4)), socket.Registers[0x10] << 8 | socket.Registers[0x11]);

    private void Connect(Connection socket)
    {
        IPEndPoint target = Destination(socket);
        if (!IsAllowed(target))
        {
            socket.Fail(InterruptTimeout);
            return;
        }

        socket.Remote = target;
        socket.State = SynSent;
        socket.Connecting = socket.Host!.ConnectAsync(target);
        PollConnect(socket);
    }

    private static void PollConnect(Connection socket)
    {
        if (socket.Connecting is not { IsCompleted: true } connecting) return;
        socket.Connecting = null;
        if (connecting.IsCompletedSuccessfully)
        {
            socket.State = Established;
            socket.Interrupt |= InterruptConnected;
        }
        else
        {
            _ = connecting.Exception; // observed: the guest sees the timeout interrupt
            socket.Fail(InterruptTimeout);
        }
    }

    private static byte[] Pending(Connection socket)
    {
        int length = Math.Min((int)(ushort)(socket.TransmitWrite - socket.TransmitRead), BufferSize);
        var data = new byte[length];
        for (int index = 0; index < length; index++) data[index] = socket.Transmit[(socket.TransmitRead + index) & (BufferSize - 1)];
        return data;
    }

    private static void PollSend(Connection socket)
    {
        if (!socket.Sending) return;
        byte[] data = Pending(socket);
        int sent = data.Length == 0 ? 0 : socket.Host!.Send(data, 0, data.Length, SocketFlags.None, out SocketError error);
        if (sent > 0) socket.TransmitRead += (ushort)sent;
        if (socket.TransmitRead != socket.TransmitWrite)
        {
            if (data.Length > 0 && sent == 0) CheckStillOpen(socket);
            return;
        }

        socket.Sending = false;
        socket.Interrupt |= InterruptSent;
    }

    // A full send buffer is retried on the next poll; anything else shows when the socket is read.
    private static void CheckStillOpen(Connection socket)
    {
        if (!socket.Host!.Connected) socket.Fail(InterruptDisconnected);
    }

    private void SendDatagram(Connection socket)
    {
        IPEndPoint target = Destination(socket);
        byte[] data = Pending(socket);
        socket.TransmitRead = socket.TransmitWrite;
        if (!IsAllowed(target))
        {
            socket.Interrupt |= InterruptTimeout;
            return;
        }

        socket.Remote = target;
        socket.Peers.Add(target.Address);
        socket.Host!.SendTo(data, target);
        socket.Interrupt |= InterruptSent;
    }

    private void PollTcpReceive(Connection socket)
    {
        int free = BufferSize - socket.ReceivedSize;
        if (free <= 0 || !socket.Host!.Poll(0, SelectMode.SelectRead)) return;
        int count = socket.Host.Receive(_datagram, 0, free, SocketFlags.None);
        if (count == 0)
        {
            socket.State = CloseWait;
            socket.Interrupt |= InterruptDisconnected;
            return;
        }

        socket.Store(_datagram.AsSpan(0, count));
    }

    private void PollUdpReceive(Connection socket)
    {
        while (socket.Host!.Available > 0)
        {
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            int count;
            // Windows reports an unreachable port of an earlier datagram here; the socket still works.
            try { count = socket.Host.ReceiveFrom(_datagram, ref sender); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
            IPEndPoint from = (IPEndPoint)sender;
            // A datagram that does not fit is lost, as on the chip.
            if (!socket.Peers.Contains(from.Address) || count + 8 > BufferSize - socket.ReceivedSize) continue;
            var header = new byte[8];
            from.Address.GetAddressBytes().CopyTo(header, 0);
            header[4] = High(from.Port);
            header[5] = (byte)from.Port;
            header[6] = High(count);
            header[7] = (byte)count;
            socket.Store(header);
            socket.Store(_datagram.AsSpan(0, count));
        }
    }

    private static string StateName(byte state) => state switch
    {
        Init => "init",
        SynSent => "connecting",
        Established => "established",
        CloseWait => "close-wait",
        Udp => "udp",
        _ => "closed",
    };

    private sealed class Connection
    {
        public readonly byte[] Registers = new byte[256];
        public readonly byte[] Transmit = new byte[BufferSize];
        public readonly byte[] Received = new byte[BufferSize];
        public readonly HashSet<IPAddress> Peers = [];
        public Socket? Host;
        public Task? Connecting;
        public IPEndPoint? Remote;
        public byte State, Interrupt;
        public ushort TransmitRead, TransmitWrite, ReceiveRead, ConsumedRead;
        public int ReceivedSize;
        public bool Sending;

        public void Store(ReadOnlySpan<byte> data)
        {
            int offset = ConsumedRead + ReceivedSize;
            for (int index = 0; index < data.Length; index++) Received[(offset + index) & (BufferSize - 1)] = data[index];
            ReceivedSize += data.Length;
            Interrupt |= InterruptReceived;
        }

        public void ResetPointers()
        {
            TransmitRead = TransmitWrite = ReceiveRead = ConsumedRead = 0;
            ReceivedSize = 0;
            Interrupt = 0;
        }

        public void Close()
        {
            Host?.Dispose();
            Host = null;
            Connecting?.ContinueWith(static task => _ = task.Exception, TaskScheduler.Default);
            Connecting = null;
            Remote = null;
            Peers.Clear();
            Sending = false;
            State = Closed;
        }

        public void Fail(byte interrupt)
        {
            Close();
            Interrupt |= interrupt;
        }

        public void Clear()
        {
            Close();
            ResetPointers();
            Array.Clear(Registers);
        }
    }
}
