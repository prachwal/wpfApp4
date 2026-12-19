using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Devices.Z80Pio;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.Machines.Einstein;

public sealed record EinsteinBusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] FloppyDisk,
    long FrameCycle,
    int NextLine,
    bool RomPagedIn,
    bool Extended256k);

public sealed class EinsteinBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
{
    public const int ClockHz = 4_000_000; // 4.0 MHz Z80
    public const int CyclesPerLine = 256;
    public const int LinesPerFrame = 312;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 8 * 1024; // 8 KB MOS ROM
    public const int BaseRamSize = 64 * 1024; // 64 KB RAM standard
    public const int ExtendedRamSize = 256 * 1024; // 256 KB for einstein-256

    private readonly byte[] _rom = new byte[RomSize];
    private readonly byte[] _ram;
    private readonly bool _extended256k;
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();
    private readonly PcmRing _pcmRing = new(Ay38910.SampleRateHz);

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[] _keyboardRows = new bool[8];
    private byte[] _floppyDisk = [];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private bool _romPagedIn = true;

    private byte _ayRegisterSelect;

    public EinsteinBus(byte[]? biosRom = null, bool extended256k = false)
    {
        _extended256k = extended256k;
        _ram = new byte[_extended256k ? ExtendedRamSize : BaseRamSize];

        if (biosRom is not null)
        {
            Array.Copy(biosRom, 0, _rom, 0, Math.Min(biosRom.Length, RomSize));
        }
        else
        {
            _rom[0] = 0xF3; // DI
            _rom[1] = 0xC3; // JP 0x0000
            _rom[2] = 0x00;
            _rom[3] = 0x00;
        }

        Vdp = new Tms9918a();
        Psg = new Ay38910(ClockHz, AyVariant.Ay38910);
        Psg.AttachOutput(_pcmRing);
        Pio = new Z80Pio();
        Fdc = new Wd1793();

        Reset();
    }

    public string Name => "Tatung Einstein Bus";
    public Tms9918a Vdp { get; }
    public Ay38910 Psg { get; }
    public Z80Pio Pio { get; }
    public Wd1793 Fdc { get; }

    public bool RomPagedIn => _romPagedIn;
    public bool Extended256k => _extended256k;
    public bool HasDisk => _floppyDisk.Length > 0;

    public (int Width, int Height) FrameSize => (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Ay38910.SampleRateHz;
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
        Pio.Reset();
        Fdc.Reset();
        _frameCycle = 0;
        _nextLine = 0;
        _romPagedIn = true;
        _ayRegisterSelect = 0;
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles);
        Fdc.Advance(cycles);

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
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x8000)
        {
            if (_romPagedIn && address < RomSize)
            {
                return _rom[address % RomSize];
            }
            return _ram[address];
        }
        else
        {
            return _ram[address];
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address < 0x8000)
        {
            if (!_romPagedIn || address >= RomSize)
            {
                _ram[address] = value;
            }
        }
        else
        {
            _ram[address] = value;
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (p == 0x03)
        {
            return Psg.Read(_ayRegisterSelect);
        }
        else if (p == 0x09)
        {
            return Vdp.Read(1);
        }
        else if (p == 0x08)
        {
            return Vdp.Read(0);
        }
        else if (p >= 0x18 && p <= 0x1B)
        {
            return Fdc.In((ushort)(p - 0x18));
        }
        else if (p >= 0x30 && p <= 0x33)
        {
            ushort pioPort = (ushort)(p - 0x30);
            return Pio.In(pioPort);
        }
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (p == 0x02)
        {
            _ayRegisterSelect = value;
        }
        else if (p == 0x03)
        {
            Psg.Write(_ayRegisterSelect, value);
        }
        else if (p == 0x09)
        {
            Vdp.Write(1, value);
        }
        else if (p == 0x08)
        {
            Vdp.Write(0, value);
        }
        else if (p >= 0x18 && p <= 0x1B)
        {
            Fdc.Out((ushort)(p - 0x18), value);
        }
        else if (p == 0x20)
        {
            _romPagedIn = (value & 0x01) == 0;
        }
        else if (p == 0x23)
        {
            Fdc.SelectedDrive = value & 0x03;
        }
        else if (p >= 0x30 && p <= 0x33)
        {
            ushort pioPort = (ushort)(p - 0x30);
            Pio.Out(pioPort, value);
        }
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

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            if (argb.Length < _frame.Length)
            {
                return 0;
            }
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => _pcmRing.Read(destination);

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is 1 or 2)
        {
            _joysticks[port - 1] = buttons;
        }
    }

    public JoystickButtons GetJoystick(int port) => port is 1 or 2 ? _joysticks[port - 1] : 0;

    public void SetKey(string keyName, bool pressed)
    {
    }

    public void InsertDisk(byte[] diskData)
    {
        _floppyDisk = diskData ?? [];
    }

    public void EjectDisk() => InsertDisk([]);

    public EinsteinBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        (byte[])_floppyDisk.Clone(),
        _frameCycle,
        _nextLine,
        _romPagedIn,
        _extended256k);

    public void RestoreState(EinsteinBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_rom, 0);
        _floppyDisk = (byte[])snapshot.FloppyDisk.Clone();
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _romPagedIn = snapshot.RomPagedIn;
    }
}
