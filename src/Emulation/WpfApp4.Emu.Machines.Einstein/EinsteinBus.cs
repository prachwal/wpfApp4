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
    bool Extended256k,
    EinsteinSerialState? Serial = null, Z80PioStateSnapshot? Pio = null,
    byte[]? TapeWave = null, long TapeCycles = 0, bool TapePlaying = false, long TapeSamplePhase = 0);

public sealed partial class EinsteinBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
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
    private readonly bool[,] _keyMatrix = new bool[8, 8]; // [row 0..7, col 0..7]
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
        Psg.PortAOutput += _ => UpdateKeyboardInputs();
        Pio = new Z80Pio();
        Pio.PortAOutput += PrintByte;
        Fdc = new Wd1793(byteCycles: ClockHz * 32 / 1_000_000, cpuClockHz: ClockHz, doubleDensity: true);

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
        Pio.PortBInput = 0xff;
        StrobeUserPort();
        ResetSerial();
        Fdc.Reset();
        _frameCycle = 0;
        _nextLine = 0;
        _romPagedIn = true;
        _ayRegisterSelect = 0;
        _tapePlaying = false;
        _tapeCycles = _tapeSamplePhase = 0;
        _tapeAudio.Clear();
        UpdateKeyboardInputs();
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        AdvanceTape(cycles);
        Psg.Advance(cycles);
        AdvanceSerial(cycles);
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
        _ram[address] = value;
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (p is >= 0x10 and <= 0x17) return ReadUsart((p & 1) != 0);
        if (p is >= 0x28 and <= 0x2f) return ReadCtc(p & 3);
        if (p is 0x02 or 0x03)
        {
            return Psg.ReadRegister(_ayRegisterSelect);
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
            ushort pioPort = (ushort)(((p & 1) << 1) | ((p & 2) >> 1));
            return Pio.In(pioPort);
        }
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (p is >= 0x10 and <= 0x17) { WriteUsart((p & 1) != 0, value); return; }
        if (p is >= 0x28 and <= 0x2f) { WriteCtc(p & 3, value); return; }
        if (p == 0x02)
        {
            _ayRegisterSelect = value;
            Psg.Out(0, value);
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
        else if (p == 0x24)
        {
            _romPagedIn = !_romPagedIn;
        }
        else if (p == 0x23)
        {
            int driveMask = value & 0x0F;
            if (driveMask != 0)
            {
                Fdc.SelectedDrive = System.Numerics.BitOperations.TrailingZeroCount((uint)driveMask);
                Fdc.MotorOn = true;
            }
            else
            {
                Fdc.MotorOn = false;
            }
            Fdc.SelectedSide = (value & 0x10) != 0 ? 1 : 0;
        }
        else if (p >= 0x30 && p <= 0x33)
        {
            ushort pioPort = (ushort)(((p & 1) << 1) | ((p & 2) >> 1));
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

    public int ReadSamples(Span<short> destination)
    {
        int count = _pcmRing.Read(destination);
        if (_tapeWave is not null)
        {
            Span<short> tape = stackalloc short[1024];
            for (int offset = 0; offset < count;)
            {
                int read = _tapeAudio.Read(tape[..Math.Min(tape.Length, count - offset)]);
                for (int i = 0; i < read; i++)
                    destination[offset + i] = (short)Math.Clamp(destination[offset + i] + tape[i], short.MinValue, short.MaxValue);
                if (read == 0) break;
                offset += read;
            }
        }
        return count;
    }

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
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return;
        }

        if (TryMapKeyName(keyName, out int row, out int col))
        {
            _keyMatrix[row, col] = pressed;
            UpdateKeyboardInputs();
        }
    }

    private void UpdateKeyboardInputs()
    {
        byte ayPortA = (Psg.ReadRegister(7) & 0x40) != 0 ? Psg.ReadRegister(14) : (byte)0xFF;
        byte portB = 0xFF;
        for (int col = 0; col < 8; col++)
        {
            if ((ayPortA & (1 << col)) == 0)
            {
                for (int row = 0; row < 8; row++)
                {
                    if (_keyMatrix[row, col])
                    {
                        portB &= (byte)~(1 << row);
                    }
                }
            }
        }
        Psg.PortBInput = _extended256k ? (byte)((portB & 0x7f) | (TapeLevel > 0 ? 0x80 : 0)) : portB;
    }

    private static bool TryMapKeyName(string keyName, out int row, out int col)
    {
        // Tatung Einstein TC01 8x8 keyboard matrix (AY Port A cols active-low, Port B rows active-low)
        switch (keyName.ToUpperInvariant())
        {
            // Row 0: F1..F7, ESCAPE? Standard Einstein matrix (rows 0..7, cols 0..7):
            case "D1" or "1": row = 0; col = 0; return true;
            case "D2" or "2": row = 0; col = 1; return true;
            case "D3" or "3": row = 0; col = 2; return true;
            case "D4" or "4": row = 0; col = 3; return true;
            case "D5" or "5": row = 0; col = 4; return true;
            case "D6" or "6": row = 0; col = 5; return true;
            case "D7" or "7": row = 0; col = 6; return true;
            case "D8" or "8": row = 0; col = 7; return true;

            case "D9" or "9": row = 1; col = 0; return true;
            case "D0" or "0": row = 1; col = 1; return true;
            case "OEMMINUS" or "-": row = 1; col = 2; return true;
            case "OEMPLUS" or "=": row = 1; col = 3; return true;
            case "BACK" or "DELETE": row = 1; col = 4; return true;
            case "ESCAPE": row = 1; col = 5; return true;
            case "Q": row = 1; col = 6; return true;
            case "W": row = 1; col = 7; return true;

            case "E": row = 2; col = 0; return true;
            case "R": row = 2; col = 1; return true;
            case "T": row = 2; col = 2; return true;
            case "Y": row = 2; col = 3; return true;
            case "U": row = 2; col = 4; return true;
            case "I": row = 2; col = 5; return true;
            case "O": row = 2; col = 6; return true;
            case "P": row = 2; col = 7; return true;

            case "A": row = 3; col = 0; return true;
            case "S": row = 3; col = 1; return true;
            case "D": row = 3; col = 2; return true;
            case "F": row = 3; col = 3; return true;
            case "G": row = 3; col = 4; return true;
            case "H": row = 3; col = 5; return true;
            case "J": row = 3; col = 6; return true;
            case "K": row = 3; col = 7; return true;

            case "L": row = 4; col = 0; return true;
            case "OEMSEMICOLON" or ";": row = 4; col = 1; return true;
            case "OEMQUOTES" or "'": row = 4; col = 2; return true;
            case "RETURN" or "ENTER": row = 4; col = 3; return true;
            case "Z": row = 4; col = 4; return true;
            case "X": row = 4; col = 5; return true;
            case "C": row = 4; col = 6; return true;
            case "V": row = 4; col = 7; return true;

            case "B": row = 5; col = 0; return true;
            case "N": row = 5; col = 1; return true;
            case "M": row = 5; col = 2; return true;
            case "OEMCOMMA" or ",": row = 5; col = 3; return true;
            case "OEMPERIOD" or ".": row = 5; col = 4; return true;
            case "OEMQUESTION" or "/": row = 5; col = 5; return true;
            case "SPACE": row = 5; col = 6; return true;
            case "CAPSLOCK": row = 5; col = 7; return true;

            case "LEFTSHIFT" or "RIGHTSHIFT" or "SHIFT": row = 6; col = 0; return true;
            case "LEFTCTRL" or "RIGHTCTRL" or "CTRL": row = 6; col = 1; return true;
            case "TAB": row = 6; col = 2; return true;
            case "LEFT": row = 6; col = 4; return true;
            case "RIGHT": row = 6; col = 5; return true;
            case "UP": row = 6; col = 6; return true;
            case "DOWN": row = 6; col = 7; return true;

            case "F1": row = 7; col = 0; return true;
            case "F2": row = 7; col = 1; return true;
            case "F3": row = 7; col = 2; return true;
            case "F4": row = 7; col = 3; return true;
            case "F5": row = 7; col = 4; return true;
            case "F6": row = 7; col = 5; return true;
            case "F7": row = 7; col = 6; return true;
            case "PAUSE" or "BREAK": row = 7; col = 7; return true;
            default: row = 0; col = 0; return false;
        }
    }

    public void InsertDisk(byte[] diskData)
    {
        _floppyDisk = diskData ?? [];
        if (_floppyDisk.Length == 0)
        {
            Fdc.Eject(0);
            return;
        }

        if (DskImage.IsDsk(_floppyDisk))
        {
            Fdc.Insert(0, new CpcDskDiskImage(DskImage.Load(_floppyDisk, writable: false)));
        }
        else
        {
            Fdc.Eject(0);
        }
    }

    public void EjectDisk() => InsertDisk([]);

    public EinsteinBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        (byte[])_floppyDisk.Clone(),
        _frameCycle,
        _nextLine,
        _romPagedIn,
        _extended256k, _serial.Capture(), Pio.CaptureState(),
        _tapeWave?.ToArray(), _tapeCycles, _tapePlaying, _tapeSamplePhase);

    public void RestoreState(EinsteinBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_rom, 0);
        InsertDisk((byte[])snapshot.FloppyDisk.Clone());
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _romPagedIn = snapshot.RomPagedIn;
        if (snapshot.Serial is { } serial) _serial.Restore(serial);
        if (snapshot.Pio is { } pio) Pio.RestoreState(pio);
        _ = LoadTape(snapshot.TapeWave ?? []);
        _tapeCycles = snapshot.TapeCycles;
        _tapePlaying = snapshot.TapePlaying && HasTape;
        _tapeSamplePhase = snapshot.TapeSamplePhase;
        _tapeAudio.Clear();
        UpdateKeyboardInputs();
    }

    private sealed class CpcDskDiskImage(DskImage dsk) : IDiskImage
    {
        private readonly DskTrack? _track0 = dsk.Track(0, 0);
        public int Tracks => dsk.TrackCount;
        public int Sides => dsk.HeadCount;
        public int SectorsPerTrack => _track0?.Sectors.Count ?? 10;
        public int SectorSize => _track0?.Sectors.FirstOrDefault()?.Data.Length ?? 512;
        public int FirstSector => _track0?.Sectors.Min(static s => (int)s.R) ?? 0;
        public bool IsWritable => dsk.IsWritable;

        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
        {
            var t = dsk.Track(track, side) ?? throw new ArgumentOutOfRangeException(nameof(track));
            foreach (var s in t.Sectors)
            {
                if (s.R == sector)
                {
                    return s.Data;
                }
            }
            throw new ArgumentOutOfRangeException(nameof(sector));
        }

        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
        {
            if (!dsk.IsWritable) throw new InvalidOperationException("Disk is write-protected.");
            var t = dsk.Track(track, side) ?? throw new ArgumentOutOfRangeException(nameof(track));
            foreach (var s in t.Sectors)
            {
                if (s.R == sector)
                {
                    data.CopyTo(s.Data.AsSpan(0, Math.Min(data.Length, s.Data.Length)));
                    return;
                }
            }
            throw new ArgumentOutOfRangeException(nameof(sector));
        }
    }
}
