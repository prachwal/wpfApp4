namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>
/// SIO byte by byte (level B), for programs with their own SIO routine. The bus reports the command line and the bytes
/// POKEY has sent; <see cref="ProcessSerial"/> sends them on and hands FujiNet's bytes to POKEY at its serial rate.
/// All of it runs on the emulation thread. Messages and the planned synchronisation: netsio.md in
/// fujinet-emulator-bridge; NetSIO.cpp in fujinet-firmware.
/// </summary>
internal sealed partial class FujiNetSio
{
    // The device acknowledges no sooner than 850 µs after a frame (SIO timing).
    private const double AcknowledgeDelaySeconds = 0.000_850;
    private const int ReceivePollCycles = 64;

    // ponytail: bytes go to SERIN whole, not bit by bit, and a receive rate that differs from FujiNet's does not
    // garble them; a program that samples the data line itself (SKSTAT bit 4) would need the bits.
    private readonly Queue<(SerialEvent Kind, byte Value)> _events = new();
    private readonly Queue<byte> _toAtari = new();
    private readonly List<byte> _commandFrame = [];
    private readonly List<byte> _dataFrame = [];
    private Func<bool> _localD1 = static () => false;
    private bool _command;
    private bool _talking;
    private int _writeSize;
    private int _deviceBaud = NetSioHub.StandardBaud;
    private long _byteDelay;
    private long _pollDelay;

    private enum SerialEvent { CommandOn, CommandOff, Byte }

    public void BeginSerial(Func<bool> localD1)
    {
        _localD1 = localD1;
        ResetSerial();
    }

    public void ResetSerial()
    {
        _events.Clear();
        _toAtari.Clear();
        _commandFrame.Clear();
        _dataFrame.Clear();
        _command = _talking = false;
        _writeSize = 0;
        _byteDelay = _pollDelay = 0;
    }

    public void OnCommandLine(bool asserted) => _events.Enqueue((asserted ? SerialEvent.CommandOn : SerialEvent.CommandOff, 0));

    public void OnByteSent(byte value) => _events.Enqueue((SerialEvent.Byte, value));

    public void ProcessSerial(Atari800Bus bus, long cycles)
    {
        while (_events.TryDequeue(out var next))
        {
            if (next.Kind == SerialEvent.CommandOn)
            {
                _command = true;
                _talking = false;
                _writeSize = 0;
                _commandFrame.Clear();
                _dataFrame.Clear();
                _toAtari.Clear();
            }
            else if (next.Kind == SerialEvent.CommandOff)
            {
                if (_command) SendCommandFrame(bus);
                _command = false;
            }
            else if (_command)
            {
                if (_commandFrame.Count <= 5) _commandFrame.Add(next.Value);
            }
            else if (_talking)
                SendDataByte(bus, next.Value);
        }

        _byteDelay = Math.Max(0, _byteDelay - cycles);
        _pollDelay -= cycles;
        if (_pollDelay <= 0 && _toAtari.Count == 0)
        {
            _pollDelay = ReceivePollCycles;
            Receive(bus);
        }

        if (_byteDelay == 0 && _toAtari.TryDequeue(out byte value))
        {
            bus.DeliverSerialByte(value);
            _byteDelay = ByteCycles(bus);
        }
    }

    private void SendCommandFrame(Atari800Bus bus)
    {
        if (_commandFrame.Count != 5) return;
        // The local disk in D1: wins, as with the OS SIO trap; FujiNet does not hear its commands.
        if (_commandFrame[0] == 0x31 && _localD1()) return;
        LastFrame = BitConverter.ToString([.. _commandFrame], 0, 4).Replace('-', ' ');
        // Drops the data of an earlier exchange (nothing is talking now) and still applies PROCEED and INTERRUPT.
        Receive(bus);
        if (!_hub.SetSpeed(bus.Pokey.SerialOutputBaud) || !_hub.Send(0x11, []) || !_hub.Send(0x02, [.. _commandFrame]))
        {
            Interlocked.Increment(ref _timeouts);
            return;
        }

        _talking = true;
        Synchronize(bus, 0x18, []);
    }

    private void SendDataByte(Atari800Bus bus, byte value)
    {
        if (_writeSize == 0)
        {
            _hub.Send(0x01, [value]);
            return;
        }

        _dataFrame.Add(value);
        if (_dataFrame.Count < _writeSize) return;
        byte[] frame = [.. _dataFrame];
        _dataFrame.Clear();
        _writeSize = 0;
        for (int offset = 0; offset < frame.Length - 1; offset += 512)
            _hub.Send(0x02, frame.AsSpan(offset, Math.Min(512, frame.Length - 1 - offset)));
        Synchronize(bus, 0x09, [frame[^1]]);
    }

    // The emulation waits here, so the acknowledgement is in time whatever the network takes.
    private void Synchronize(Atari800Bus bus, byte type, byte[] prefix)
    {
        (byte ack, int writeSize) = _transaction.SynchronizeAsync(type, prefix, CancellationToken.None).GetAwaiter().GetResult();
        if (ack == 0)
        {
            Interlocked.Increment(ref _timeouts);
            return;
        }

        _writeSize = ack == (byte)'A' ? writeSize : 0;
        _toAtari.Enqueue(ack);
        _byteDelay = (long)(bus.ClockHz * AcknowledgeDelaySeconds) + ByteCycles(bus);
    }

    private void Receive(Atari800Bus bus)
    {
        while (_toAtari.Count == 0 && _hub.TryReceive(out byte[]? packet))
        {
            switch (packet[0])
            {
                case 0x01 or 0x02 when _talking:
                    for (int index = 1; index < packet.Length; index++) _toAtari.Enqueue(packet[index]);
                    break;
                // PROCEED and INTERRUPT are active low: "on" pulls the line down.
                case 0x30 or 0x31:
                    bus.SetSioProceedIn(packet[0] == 0x30);
                    break;
                case 0x40 or 0x41:
                    bus.SetSioInterruptIn(packet[0] == 0x40);
                    break;
                case 0x80 when packet.Length >= 5:
                    int baud = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(1));
                    if (baud > 0) _deviceBaud = baud;
                    break;
            }
        }
    }

    // A start bit, eight data bits and a stop bit.
    private long ByteCycles(Atari800Bus bus) => bus.ClockHz * 10L / _deviceBaud;
}
