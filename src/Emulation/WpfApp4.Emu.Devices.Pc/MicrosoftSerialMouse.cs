using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// Microsoft serial mouse on COM1: 1200 baud, 7N1, three-byte packets. Byte 1 is <c>1 1 LB RB Y7 Y6 X7 X6</c>, byte 2 is
/// <c>0 0 X5..X0</c> and byte 3 is <c>0 0 Y5..Y0</c>, with 8-bit two's complement motion split across the bytes. The mouse
/// is powered by DTR and RTS: when both rise it identifies itself with the letter 'M' (Microsoft Serial Mouse protocol;
/// the delay and packet pacing follow wpf-app <c>PcSerialMouse.cs</c>).
/// </summary>
/// <remarks>
/// ponytail: the UART paces the bytes (one frame time each at 1200 baud), so the mouse only queues whole packets.
/// Motion is clamped to the 8-bit range per packet and sent in the next one. Upgrade path: the mouse-systems 5-byte protocol.
/// </remarks>
public sealed class MicrosoftSerialMouse(ISerialMachinePort port, long clockHz) : IDevice
{
    public static readonly SerialLineSettings Format = new(1200, 7, SerialParity.None, 1);
    public const byte IdentifyByte = (byte)'M';

    private readonly Lock _gate = new();
    private readonly ISerialMachinePort _port = port ?? throw new ArgumentNullException(nameof(port));
    private readonly long _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    private int _x, _y;
    private bool _left, _right, _sentLeft, _sentRight, _powered;
    private long _identifyCycles, _packetCycles;

    public string Name => "Microsoft serial mouse";

    /// <summary>Stan można zapisać, gdy mysz jest podłączona do lokalnego UART bez połączenia z hostem.</summary>
    public bool CanCaptureState => _port is Uart8250 { CanCaptureState: true };

    public MicrosoftSerialMouseState CaptureState()
    {
        lock (_gate)
        {
            if (!CanCaptureState) throw new NotSupportedException("Serial mouse is not connected to a local UART.");
            return new(((Uart8250)_port).BasePort, _clockHz, _x, _y, _left, _right, _sentLeft, _sentRight, _powered,
                _identifyCycles, _packetCycles);
        }
    }

    public void ValidateState(MicrosoftSerialMouseState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!CanCaptureState) throw new NotSupportedException("Serial mouse is not connected to a local UART.");
        if (state.UartBasePort != ((Uart8250)_port).BasePort || state.ClockHz != _clockHz
            || state.X is < short.MinValue or > short.MaxValue || state.Y is < short.MinValue or > short.MaxValue
            || state.IdentifyCycles > _clockHz * 14 / 1000 || state.PacketCycles > _clockHz / 40)
            throw new InvalidDataException("Invalid or incompatible serial mouse state.");
    }

    public void RestoreState(MicrosoftSerialMouseState state)
    {
        lock (_gate)
        {
            ValidateState(state);
            _x = state.X; _y = state.Y; _left = state.Left; _right = state.Right;
            _sentLeft = state.SentLeft; _sentRight = state.SentRight; _powered = state.Powered;
            _identifyCycles = state.IdentifyCycles; _packetCycles = state.PacketCycles;
        }
    }

    /// <summary>Host motion in pixels, accumulated until the next packet.</summary>
    public void Move(int deltaX, int deltaY)
    {
        lock (_gate)
        {
            _x = Math.Clamp(_x + deltaX, short.MinValue, short.MaxValue);
            _y = Math.Clamp(_y + deltaY, short.MinValue, short.MaxValue);
        }
    }

    public void SetButtons(bool left, bool right)
    {
        lock (_gate) (_left, _right) = (left, right);
    }

    // perf-todo: takes _gate on every Advance while the mouse is fitted (uncontended, only the host thread competes); a volatile "nothing to do" flag would skip it when idle.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        lock (_gate)
        {
            var powered = _port.ComputerLines is { Dtr: true, Rts: true };
            if (powered != _powered)
            {
                _powered = powered;
                // The identification byte follows power-up after about 14 ms; power-down forgets it.
                _identifyCycles = powered ? _clockHz * 14 / 1000 : 0;
            }

            if (!_powered) return;
            if (_identifyCycles > 0)
            {
                _identifyCycles -= cycles;
                if (_identifyCycles <= 0) _ = _port.TrySendToComputer(IdentifyByte);
                return;
            }

            _packetCycles -= cycles;
            if (_packetCycles > 0 || (_x == 0 && _y == 0 && _left == _sentLeft && _right == _sentRight)) return;
            SendPacket();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _x = _y = 0;
            _left = _right = _sentLeft = _sentRight = _powered = false;
            _identifyCycles = _packetCycles = 0;
        }
    }

    // Caller holds _gate. One packet per 25 ms at most (wpf-app PcSerialMouse: clockHz / 40 between packets).
    private void SendPacket()
    {
        var dx = Math.Clamp(_x, -128, 127);
        var dy = Math.Clamp(_y, -128, 127);
        _x -= dx;
        _y -= dy;
        var first = 0x40 | (_left ? 0x20 : 0) | (_right ? 0x10 : 0) | ((dy >> 4) & 0x0C) | ((dx >> 6) & 0x03);
        _ = _port.TrySendToComputer((byte)first);
        _ = _port.TrySendToComputer((byte)(dx & 0x3F));
        _ = _port.TrySendToComputer((byte)(dy & 0x3F));
        (_sentLeft, _sentRight) = (_left, _right);
        _packetCycles = _clockHz / 40;
    }
}
