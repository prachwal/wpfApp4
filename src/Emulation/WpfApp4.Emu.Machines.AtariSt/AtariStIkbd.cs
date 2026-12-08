using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStIkbdSnapshot(byte[] Receive, JoystickButtons[] Joysticks, byte Control, byte LastData,
    byte MouseButtons, int MouseX, int MouseY, bool ExpectResetParameter);

public sealed class AtariStIkbd : IDevice
{
    public const int JoystickPorts = 2;
    private const int ReceiveCapacity = 128;
    private readonly Mfp68901 _mfp;
    private readonly Mc6850Acia _acia;
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[JoystickPorts];
    private byte _mouseButtons;
    private bool _expectResetParameter;
    private int _mouseX;
    private int _mouseY;

    public AtariStIkbd(Mfp68901 mfp)
    {
        _mfp = mfp ?? throw new ArgumentNullException(nameof(mfp));
        _acia = new Mc6850Acia(ReceiveCapacity, defaultReceiveData: 0, onTransmit: HandleCommand, onStateChanged: UpdateAciaLine);
    }

    public string Name => "Atari ST IKBD / ACIA";
    public byte Status => _acia.Status;

    public AtariStIkbdSnapshot CaptureState() =>
        new(_acia.CaptureReceiveQueue(), (JoystickButtons[])_joysticks.Clone(), _acia.Control, _acia.ReceiveData,
            _mouseButtons, _mouseX, _mouseY, _expectResetParameter);

    public void RestoreState(AtariStIkbdSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Joysticks.Length != JoystickPorts) throw new ArgumentException("Invalid IKBD snapshot.", nameof(snapshot));
        Array.Copy(snapshot.Joysticks, _joysticks, JoystickPorts);
        _mouseButtons = snapshot.MouseButtons;
        _mouseX = snapshot.MouseX;
        _mouseY = snapshot.MouseY;
        _expectResetParameter = snapshot.ExpectResetParameter;
        _acia.RestoreState(snapshot.Control, 0, snapshot.LastData, snapshot.Receive);
    }

    public byte Read(int register) => _acia.Read(register);

    public void Write(int register, byte value) => _acia.Write(register, value);

    public void SendKey(byte scanCode, bool pressed) => _acia.Enqueue((byte)(pressed ? scanCode & 0x7F : scanCode | 0x80));
    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if ((uint)port >= JoystickPorts) throw new ArgumentOutOfRangeException(nameof(port));
        _joysticks[port] = buttons;
    }
    public JoystickButtons GetJoystick(int port) => (uint)port < JoystickPorts ? _joysticks[port] : throw new ArgumentOutOfRangeException(nameof(port));
    public void MouseSync(double x, double y) { _mouseX = (int)Math.Round(x); _mouseY = (int)Math.Round(y); SendMousePacket(0, 0); }
    public void MouseMove(double dx, double dy) { var x = (int)Math.Clamp(Math.Round(dx), -127, 127); var y = (int)Math.Clamp(Math.Round(dy), -127, 127); _mouseX = (_mouseX + x) & 0xFFFF; _mouseY = (_mouseY + y) & 0xFFFF; SendMousePacket(x, y); }
    public void MouseButtons(bool left, bool right) { var next = (byte)((left ? 0x02 : 0) | (right ? 0x01 : 0)); if (_mouseButtons != next) { _mouseButtons = next; SendMousePacket(0, 0); } }

    public void Reset()
    {
        _expectResetParameter = false;
        _mouseButtons = 0;
        Array.Clear(_joysticks);
        _acia.Reset();
    }
    public void Advance(long cycles) { }

    private void HandleCommand(byte command)
    {
        if (_expectResetParameter)
        {
            _expectResetParameter = false;
            if (command == 0x01) _acia.Enqueue(0xF0);
            return;
        }
        switch (command)
        {
            case 0x80: _expectResetParameter = true; break;
            case 0x16: _acia.Enqueue(0xFD); _acia.Enqueue(JoystickByte(_joysticks[0])); _acia.Enqueue(JoystickByte(_joysticks[1])); break;
            case 0x17: _acia.Enqueue(0xFE); _acia.Enqueue(JoystickByte(_joysticks[0])); _acia.Enqueue(0xFF); _acia.Enqueue(JoystickByte(_joysticks[1])); break;
        }
    }
    private void SendMousePacket(int dx, int dy) =>
        _acia.TryEnqueue([(byte)(0xF8 | (_mouseButtons & 3)), (byte)dx, (byte)dy]);
    private void UpdateAciaLine()
    {
        var gpip = _mfp.GpipInput;
        _mfp.GpipInput = _acia.HasReceiveData ? (byte)(gpip & 0xEF) : (byte)(gpip | 0x10);
    }
    private static byte JoystickByte(JoystickButtons buttons) => (byte)(((buttons & JoystickButtons.Up) != 0 ? 1 : 0)
        | ((buttons & JoystickButtons.Down) != 0 ? 2 : 0) | ((buttons & JoystickButtons.Left) != 0 ? 4 : 0)
        | ((buttons & JoystickButtons.Right) != 0 ? 8 : 0) | ((buttons & JoystickButtons.Fire) != 0 ? 0x80 : 0));
}
