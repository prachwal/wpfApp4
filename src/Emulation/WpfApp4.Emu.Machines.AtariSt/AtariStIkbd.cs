using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStIkbdSnapshot(byte[] Receive, JoystickButtons[] Joysticks, byte Control, byte LastData,
    byte MouseButtons, int MouseX, int MouseY, bool ExpectResetParameter, byte[]? Parameters = null,
    int ParameterCount = 0, byte CurrentCommand = 0, byte[]? Clock = null, long ClockCycles = 0, bool JoystickEvents = false,
    bool MouseEnabled = true, byte MouseAction = 0);

public sealed class AtariStIkbd : IDevice
{
    public const int JoystickPorts = 2;
    private const int ReceiveCapacity = 128;
    private const int ClockBytes = 6;
    private const int CyclesPerSecond = 8_000_000;
    private readonly Mfp68901 _mfp;
    private readonly Mc6850Acia _acia;
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[JoystickPorts];
    private readonly byte[] _parameters = new byte[ClockBytes];
    private readonly byte[] _clock = [0x00, 0x01, 0x01, 0x00, 0x00, 0x00];
    private readonly int _clockHz;
    private byte _mouseButtons;
    private bool _expectResetParameter;
    private int _parameterCount;
    private byte _currentCommand;
    private long _clockCycles;
    private bool _joystickEvents;
    private bool _mouseEnabled = true;
    private byte _mouseAction;
    private int _mouseX;
    private int _mouseY;

    public AtariStIkbd(Mfp68901 mfp, int clockHz = CyclesPerSecond)
    {
        _mfp = mfp ?? throw new ArgumentNullException(nameof(mfp));
        _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
        _acia = new Mc6850Acia(ReceiveCapacity, defaultReceiveData: 0, onTransmit: HandleCommand, onStateChanged: UpdateAciaLine);
    }

    public string Name => "Atari ST IKBD / ACIA";
    public byte Status => _acia.Status;

    public AtariStIkbdSnapshot CaptureState() =>
        new(_acia.CaptureReceiveQueue(), (JoystickButtons[])_joysticks.Clone(), _acia.Control, _acia.ReceiveData,
            _mouseButtons, _mouseX, _mouseY, _expectResetParameter, (byte[])_parameters.Clone(), _parameterCount,
            _currentCommand, (byte[])_clock.Clone(), _clockCycles, _joystickEvents, _mouseEnabled, _mouseAction);

    public void RestoreState(AtariStIkbdSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Joysticks.Length != JoystickPorts) throw new ArgumentException("Invalid IKBD snapshot.", nameof(snapshot));
        Array.Copy(snapshot.Joysticks, _joysticks, JoystickPorts);
        _mouseButtons = snapshot.MouseButtons;
        _mouseX = snapshot.MouseX;
        _mouseY = snapshot.MouseY;
        _expectResetParameter = snapshot.ExpectResetParameter;
        if (snapshot.Parameters is { Length: ClockBytes }) snapshot.Parameters.CopyTo(_parameters, 0);
        _parameterCount = snapshot.ParameterCount;
        _currentCommand = snapshot.CurrentCommand;
        if (snapshot.Clock is { Length: ClockBytes }) snapshot.Clock.CopyTo(_clock, 0);
        _clockCycles = snapshot.ClockCycles;
        _joystickEvents = snapshot.JoystickEvents;
        _mouseEnabled = snapshot.MouseEnabled;
        _mouseAction = snapshot.MouseAction;
        _acia.RestoreState(snapshot.Control, 0, snapshot.LastData, snapshot.Receive);
    }

    public byte Read(int register) => _acia.Read(register);

    public void Write(int register, byte value) => _acia.Write(register, value);

    public void SendKey(byte scanCode, bool pressed) => _acia.Enqueue((byte)(pressed ? scanCode & 0x7F : scanCode | 0x80));
    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if ((uint)port >= JoystickPorts) throw new ArgumentOutOfRangeException(nameof(port));
        if (_joysticks[port] == buttons) return;
        _joysticks[port] = buttons;
        if (_joystickEvents) _acia.TryEnqueue([(byte)0xFE, (byte)port, JoystickByte(buttons)]);
    }
    public JoystickButtons GetJoystick(int port) => (uint)port < JoystickPorts ? _joysticks[port] : throw new ArgumentOutOfRangeException(nameof(port));
    public void MouseSync(double x, double y) { _mouseX = (int)Math.Clamp(Math.Round(x), 0, 0xFFFF); _mouseY = (int)Math.Clamp(Math.Round(y), 0, 0xFFFF); if (_mouseEnabled) SendMousePacket(0, 0); }
    public void MouseMove(double dx, double dy) { var x = (int)Math.Clamp(Math.Round(dx), -127, 127); var y = (int)Math.Clamp(Math.Round(dy), -127, 127); _mouseX = (_mouseX + x) & 0xFFFF; _mouseY = (_mouseY + y) & 0xFFFF; if (_mouseEnabled) SendMousePacket(x, y); }
    public void MouseButtons(bool left, bool right) { var next = (byte)((left ? 0x02 : 0) | (right ? 0x01 : 0)); if (_mouseButtons != next) { _mouseButtons = next; if (_mouseEnabled) SendMousePacket(0, 0); } }

    public void Reset()
    {
        _expectResetParameter = false;
        _parameterCount = 0;
        _joystickEvents = false;
        _mouseEnabled = true;
        _mouseAction = 0;
        _mouseButtons = 0;
        Array.Clear(_joysticks);
        _acia.Reset();
    }
    public void Advance(long cycles)
    {
        _clockCycles += cycles;
        while (_clockCycles >= _clockHz)
        {
            _clockCycles -= _clockHz;
            IncrementClock();
        }
    }

    private void HandleCommand(byte command)
    {
        if (_expectResetParameter)
        {
            _expectResetParameter = false;
            if (command == 0x01) _acia.Enqueue(0xF0);
            return;
        }
        if (_parameterCount > 0)
        {
            int index = ExpectedParameters(_currentCommand) - _parameterCount;
            _parameters[index] = command;
            if (--_parameterCount == 0) CompleteCommand(_currentCommand);
            return;
        }
        int parameterCount = ExpectedParameters(command);
        if (parameterCount > 0)
        {
            _currentCommand = command;
            _parameterCount = parameterCount;
            return;
        }
        CompleteCommand(command);
    }

    private void CompleteCommand(byte command)
    {
        switch (command)
        {
            case 0x07: _mouseAction = _parameters[0]; break;
            case 0x08: _mouseEnabled = true; break;
            case 0x09: _mouseEnabled = true; break;
            case 0x0D: _acia.TryEnqueue([(byte)0xF7, (byte)(_mouseX >> 8), (byte)_mouseX, (byte)(_mouseY >> 8), (byte)_mouseY]); break;
            case 0x12: _mouseEnabled = false; break;
            case 0x14: _joystickEvents = true; break;
            case 0x15: _joystickEvents = false; break; // joystick interrogation: reports only after command $16
            case 0x16: _acia.Enqueue(0xFD); _acia.Enqueue(JoystickByte(_joysticks[0])); _acia.Enqueue(JoystickByte(_joysticks[1])); break;
            case 0x1A: _joystickEvents = false; break;
            case 0x1B: for (int i = 0; i < ClockBytes; i++) _clock[i] = _parameters[i]; break;
            case 0x1C: _acia.TryEnqueue([(byte)0xFC, .. _clock]); break;
            case 0x80: _expectResetParameter = true; break;
        }
    }

    private static int ExpectedParameters(byte command) => command switch
    {
        0x07 => 1,
        0x09 => 4,
        0x0A or 0x0B or 0x0C => 2,
        0x0E => 5,
        0x1B => 6,
        _ => 0
    };

    private void IncrementClock()
    {
        int seconds = FromBcd(_clock[5]) + 1;
        _clock[5] = ToBcd(seconds % 60);
        if (seconds < 60) return;
        int minutes = FromBcd(_clock[4]) + 1;
        _clock[4] = ToBcd(minutes % 60);
        if (minutes < 60) return;
        int hours = FromBcd(_clock[3]) + 1;
        _clock[3] = ToBcd(hours % 24);
        if (hours < 24) return;
        int day = FromBcd(_clock[2]) + 1;
        _clock[2] = ToBcd(day > 31 ? 1 : day);
        if (day <= 31) return;
        int month = FromBcd(_clock[1]) + 1;
        _clock[1] = ToBcd(month > 12 ? 1 : month);
        if (month <= 12) return;
        _clock[0] = ToBcd((FromBcd(_clock[0]) + 1) % 100);
    }
    private static int FromBcd(byte value) => (value >> 4) * 10 + (value & 0x0F);
    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));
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
