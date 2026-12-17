using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.Machines.ColecoVision;

public sealed record ColecoVisionBusSnapshot(
    byte[] Ram,
    bool KeypadMode,
    long FrameCycle,
    int NextLine,
    bool VdpIntPending);

/// <summary>
/// ColecoVision system bus:
/// $0000-$1FFF 8 KiB BIOS ROM, $6000-$7FFF 1 KiB RAM mirrored, $8000-$FFFF 32 KiB cartridge ROM.
/// Z80 I/O ports (port &amp; 0xFF): $80-$9F keypad select, $A0-$BF TMS9918A VDP (port &amp; 1),
/// $C0-$DF joystick select, $E0-$FF SN76489 PSG write / controller read.
/// </summary>
public sealed class ColecoVisionBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IJoystickInput
{
    public const int ClockHz = 3_579_545;
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int BiosSize = 8 * 1024;
    public const int RamSize = 1024;
    public const int MaxCartridgeSize = 32 * 1024;

    private readonly byte[] _biosRom;
    private readonly byte[] _ram = new byte[RamSize];
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[] _fire2 = new bool[2];
    private readonly byte[] _keypads = [0x0F, 0x0F];
    private byte[] _cartridge = [];
    private IInterruptible? _cpu;
    private bool _keypadMode;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private bool _vdpIntPending;
    private int _resetRequested;

    public ColecoVisionBus(byte[]? biosRom = null)
    {
        if (biosRom is not null)
        {
            if (biosRom.Length != BiosSize)
            {
                throw new ArgumentException($"ColecoVision BIOS must be {BiosSize} bytes.", nameof(biosRom));
            }

            _biosRom = (byte[])biosRom.Clone();
        }
        else
        {
            _biosRom = new byte[BiosSize];
            // Minimal safe loop stub at $0000: DI; JR -2
            _biosRom[0] = 0xF3;
            _biosRom[1] = 0x18;
            _biosRom[2] = 0xFE;
        }

        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        Reset();
    }

    public string Name => "ColecoVision bus";
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public bool KeypadMode => _keypadMode;
    public bool HasCartridge => _cartridge.Length > 0;
    public ReadOnlyMemory<byte> Cartridge => _cartridge;

    public (int Width, int Height) FrameSize => (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Sn76489Psg.SampleRate;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
    }

    public void Reset()
    {
        Array.Clear(_ram);
        Vdp.Reset();
        Psg.Reset();
        _keypadMode = false;
        _frameCycle = 0;
        _nextLine = 0;
        _vdpIntPending = false;
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x2000)
        {
            return _biosRom[address];
        }

        if (address is >= 0x6000 and <= 0x7FFF)
        {
            return _ram[address & 0x03FF];
        }

        if (address >= 0x8000 && _cartridge.Length > 0)
        {
            return _cartridge[(address - 0x8000) % _cartridge.Length];
        }

        return 0xFF;
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address is >= 0x6000 and <= 0x7FFF)
        {
            _ram[address & 0x03FF] = value;
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        return (p & 0xE0) switch
        {
            0xA0 => ReadVdp(p),
            0xE0 => ReadController((p & 0x02) != 0 ? 2 : 1),
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        switch (p & 0xE0)
        {
            case 0x80:
                _keypadMode = true;
                break;
            case 0xA0:
                Vdp.Write(p, value);
                SyncVdpNmi();
                break;
            case 0xC0:
                _keypadMode = false;
                break;
            case 0xE0:
                Psg.Write(value);
                break;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        // SN76489Psg divides masterTicks by 15 internally, so scale Z80 cycles by 15 for exact 1:1 3.579545 MHz clocking.
        Psg.Advance(cycles * 15, ClockHz * 15);

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    PublishFrame();
                }
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
        }

        SyncVdpNmi();
    }

    public void InsertCartridge(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        if (romData.Length == 0 || romData.Length > MaxCartridgeSize)
        {
            throw new ArgumentException($"ColecoVision cartridge ROM must be between 1 and {MaxCartridgeSize} bytes.", nameof(romData));
        }

        _cartridge = (byte[])romData.Clone();
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        _cartridge = [];
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        return _joysticks[port - 1];
    }

    public void SetFire2(int port, bool pressed)
    {
        ValidatePort(port);
        _fire2[port - 1] = pressed;
    }

    public void SetKeypad(int port, byte keypadCode)
    {
        ValidatePort(port);
        _keypads[port - 1] = (byte)(keypadCode & 0x0F);
    }

    public void SetKeypadDigit(int port, char? key)
    {
        ValidatePort(port);
        _keypads[port - 1] = key switch
        {
            '1' => 0x0D,
            '2' => 0x07,
            '3' => 0x0C,
            '4' => 0x02,
            '5' => 0x03,
            '6' => 0x0E,
            '7' => 0x05,
            '8' => 0x01,
            '9' => 0x0B,
            '*' => 0x09,
            '0' => 0x0A,
            '#' => 0x06,
            _ => 0x0F
        };
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != Tms9918a.FrameSize)
        {
            throw new ArgumentException($"ColecoVision frame must be {Tms9918a.FrameWidth}x{Tms9918a.FrameHeight} pixels.", nameof(argb));
        }

        lock (_frameLock)
        {
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    public ColecoVisionBusSnapshot CaptureState() =>
        new((byte[])_ram.Clone(), _keypadMode, _frameCycle, _nextLine, _vdpIntPending);

    public void RestoreState(ColecoVisionBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram is null || snapshot.Ram.Length != RamSize)
        {
            throw new ArgumentException($"ColecoVision bus snapshot must contain {RamSize} bytes of RAM.", nameof(snapshot));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.FrameCycle);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.NextLine);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.NextLine, 192);

        snapshot.Ram.CopyTo(_ram, 0);
        _keypadMode = snapshot.KeypadMode;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _vdpIntPending = snapshot.VdpIntPending;
        Volatile.Write(ref _resetRequested, 0);
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    private byte ReadVdp(byte port)
    {
        byte value = Vdp.Read(port);
        SyncVdpNmi();
        return value;
    }

    private byte ReadController(int port)
    {
        int index = port - 1;
        if (_keypadMode)
        {
            byte value = (byte)(0xF0 | (_keypads[index] & 0x0F));
            if (_fire2[index])
            {
                value = (byte)(value & ~0x40);
            }

            return value;
        }

        JoystickButtons buttons = _joysticks[index];
        byte result = 0xFF;
        if ((buttons & JoystickButtons.Up) != 0) result = (byte)(result & ~0x01);
        if ((buttons & JoystickButtons.Right) != 0) result = (byte)(result & ~0x02);
        if ((buttons & JoystickButtons.Down) != 0) result = (byte)(result & ~0x04);
        if ((buttons & JoystickButtons.Left) != 0) result = (byte)(result & ~0x08);
        if ((buttons & JoystickButtons.Fire) != 0) result = (byte)(result & ~0x40);
        return result;
    }

    private void SyncVdpNmi()
    {
        bool pending = Vdp.IntPending;
        if (pending && !_vdpIntPending)
        {
            _cpu?.RaiseNmi();
        }

        _vdpIntPending = pending;
    }

    private void PublishFrame()
    {
        ReadOnlySpan<uint> palette = Tms9918a.Palette;
        lock (_frameLock)
        {
            for (int i = 0; i < _indices.Length; i++)
            {
                _frame[i] = palette[_indices[i]];
            }

            _frameVersion++;
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "ColecoVision supports controller ports 1 and 2.");
        }
    }
}
