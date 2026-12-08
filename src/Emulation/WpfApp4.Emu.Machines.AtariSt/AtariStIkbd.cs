using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStIkbdSnapshot(byte[] Receive, JoystickButtons[] Joysticks, byte Control, byte LastData,
    byte MouseButtons, int MouseX, int MouseY, bool ExpectResetParameter);

public sealed class AtariStIkbd : IDevice
{
    private const int ReceiveCapacity = 128;
    private readonly byte[] _receive = new byte[ReceiveCapacity];
    private int _receiveHead;
    private int _receiveCount;
    private readonly Mfp68901 _mfp;
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private byte _control;
    private byte _lastData;
    private byte _mouseButtons;
    private bool _expectResetParameter;
    private int _mouseX;
    private int _mouseY;

    public AtariStIkbd(Mfp68901 mfp) => _mfp = mfp;
    public string Name => "Atari ST IKBD / ACIA";
    public byte Status => (byte)(0x02 | (_receiveCount == 0 ? 0 : 0x01) | (IrqEnabled && _receiveCount != 0 ? 0x80 : 0));
    private bool IrqEnabled => (_control & 0x80) != 0;
    public const int JoystickPorts = 2;
    public AtariStIkbdSnapshot CaptureState()
    {
        var receive = new byte[_receiveCount];
        for (int i = 0; i < _receiveCount; i++) receive[i] = _receive[(_receiveHead + i) & (ReceiveCapacity - 1)];
        return new(receive, (JoystickButtons[])_joysticks.Clone(), _control, _lastData, _mouseButtons, _mouseX, _mouseY, _expectResetParameter);
    }
    public void RestoreState(AtariStIkbdSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Joysticks.Length != 2) throw new ArgumentException("Invalid IKBD snapshot.", nameof(snapshot));
        _receiveHead = 0;
        _receiveCount = 0;
        foreach (var value in snapshot.Receive) EnqueueByte(value);
        Array.Copy(snapshot.Joysticks, _joysticks, 2);
        _control = snapshot.Control; _lastData = snapshot.LastData; _mouseButtons = snapshot.MouseButtons;
        _mouseX = snapshot.MouseX; _mouseY = snapshot.MouseY; _expectResetParameter = snapshot.ExpectResetParameter;
        UpdateAciaLine();
    }

    public byte Read(int register)
    {
        if ((register & 1) == 0) return Status;
        if (TryDequeue(out var value)) _lastData = value;
        UpdateAciaLine();
        return _lastData;
    }

    public void Write(int register, byte value)
    {
        if ((register & 1) == 0)
        {
            _control = value;
            if ((value & 3) == 3) Reset();
            UpdateAciaLine();
            return;
        }
        HandleCommand(value);
    }

    public void SendKey(byte scanCode, bool pressed) => Enqueue((byte)(pressed ? scanCode & 0x7F : scanCode | 0x80));
    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if ((uint)port >= 2) throw new ArgumentOutOfRangeException(nameof(port));
        _joysticks[port] = buttons;
    }
    public JoystickButtons GetJoystick(int port) => (uint)port < 2 ? _joysticks[port] : throw new ArgumentOutOfRangeException(nameof(port));
    public void MouseSync(double x, double y) { _mouseX = (int)Math.Round(x); _mouseY = (int)Math.Round(y); SendMousePacket(0, 0); }
    public void MouseMove(double dx, double dy) { var x = (int)Math.Clamp(Math.Round(dx), -127, 127); var y = (int)Math.Clamp(Math.Round(dy), -127, 127); _mouseX = (_mouseX + x) & 0xFFFF; _mouseY = (_mouseY + y) & 0xFFFF; SendMousePacket(x, y); }
    public void MouseButtons(bool left, bool right) { var next = (byte)((left ? 0x02 : 0) | (right ? 0x01 : 0)); if (_mouseButtons != next) { _mouseButtons = next; SendMousePacket(0, 0); } }

    public void Reset()
    {
        _receiveHead = 0;
        _receiveCount = 0;
        _control = 0;
        _expectResetParameter = false;
        _lastData = 0;
        _mouseButtons = 0;
        Array.Clear(_joysticks);
        UpdateAciaLine();
    }
    public void Advance(long cycles) { }

    private void HandleCommand(byte command)
    {
        if (_expectResetParameter)
        {
            _expectResetParameter = false;
            if (command == 0x01) Enqueue(0xF0);
            return;
        }
        switch (command)
        {
            case 0x80: _expectResetParameter = true; break;
            case 0x16: Enqueue(0xFD); Enqueue(JoystickByte(_joysticks[0])); Enqueue(JoystickByte(_joysticks[1])); break;
            case 0x17: Enqueue(0xFE); Enqueue(JoystickByte(_joysticks[0])); Enqueue(0xFF); Enqueue(JoystickByte(_joysticks[1])); break;
        }
    }
    private void SendMousePacket(int dx, int dy)
    {
        if (_receiveCount > ReceiveCapacity - 3) return; // whole packet or nothing
        Enqueue((byte)(0xF8 | (_mouseButtons & 3)));
        Enqueue((byte)dx);
        Enqueue((byte)dy);
    }
    private void Enqueue(byte value) { EnqueueByte(value); UpdateAciaLine(); }
    private void EnqueueByte(byte value)
    {
        if (_receiveCount >= ReceiveCapacity) return;
        _receive[(_receiveHead + _receiveCount) & (ReceiveCapacity - 1)] = value;
        _receiveCount++;
    }
    private bool TryDequeue(out byte value)
    {
        if (_receiveCount == 0) { value = 0; return false; }
        value = _receive[_receiveHead];
        _receiveHead = (_receiveHead + 1) & (ReceiveCapacity - 1);
        _receiveCount--;
        return true;
    }
    private void UpdateAciaLine()
    {
        var gpip = _mfp.GpipInput;
        _mfp.GpipInput = _receiveCount != 0 ? (byte)(gpip & 0xEF) : (byte)(gpip | 0x10);
    }
    private static byte JoystickByte(JoystickButtons buttons) => (byte)(((buttons & JoystickButtons.Up) != 0 ? 1 : 0)
        | ((buttons & JoystickButtons.Down) != 0 ? 2 : 0) | ((buttons & JoystickButtons.Left) != 0 ? 4 : 0)
        | ((buttons & JoystickButtons.Right) != 0 ? 8 : 0) | ((buttons & JoystickButtons.Fire) != 0 ? 0x80 : 0));
}
