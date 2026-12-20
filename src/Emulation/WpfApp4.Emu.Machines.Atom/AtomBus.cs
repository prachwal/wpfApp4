using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.CoCo;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Atom;

public sealed record AtomBusSnapshot(
    byte[] Ram,
    byte[] Vram,
    byte[] UtilityRom,
    byte[] BasicRom,
    byte PpiPortA,
    byte PpiPortB,
    byte PpiPortC,
    byte PpiControl,
    Via6522State Via,
    AtomCassetteState? Cassette = null,
    long CassetteClock = 0,
    byte[]? DosRom = null,
    AtomFdcState? Fdc = null,
    CassetteSignalState? TapeRecording = null);

public sealed class AtomBus : IBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IMatrixKeyboard
{
    public const string AtomProfile = "atom";
    public const string Atom2kProfile = "atom-2k";
    public const int ClockHz = 1_000_000; // 1.0 MHz 6502
    public const int FrameRate = 60;
    public const int CyclesPerFrame = ClockHz / FrameRate;

    private readonly byte[] _ram;
    private readonly byte[] _vram = new byte[0x1800]; // 6 KB Video RAM: 0x8000–0x97FF
    private readonly byte[] _utilityRom = new byte[0x1000]; // 4 KB: 0xA000–0xAFFF
    private readonly byte[] _basicRom = new byte[0x4000]; // 16 KB: 0xC000–0xFFFF
    private readonly Ppi8255 _ppi;
    public AtomCassetteDeck Cassette { get; } = new();
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    public AtomFdc8271? Fdc { get; private set; }
    private byte[]? _dosRom;
    public void AttachDiskController(ReadOnlySpan<byte> dosRom)
    {
        if (dosRom.Length != 0x1000) throw new ArgumentException("Atom DOS ROM must be 4 KB.", nameof(dosRom));
        _dosRom = dosRom.ToArray();
        Fdc = new AtomFdc8271();
        Fdc.Reset();
    }

    public void DetachDiskController() { Fdc = null; _dosRom = null; }
    private long _cassetteClock;
    private readonly Via6522 _via;
    public Action<byte>? PrinterByteWritten { get; set; }
    public bool ViaIrq => _via.Irq;
    private readonly Mc6847Vdg _vdg = new();

    private byte _ppiPortA;
    private byte _ppiPortB;
    private byte _ppiPortC;
    private byte _ppiControl;
    private long _frameCycle;

    private readonly byte[] _textCells = new byte[Mc6847Vdg.AlphanumericCellCount];
    private long _frameVersion;

    private readonly int _ramSize;
    private readonly bool _is2k;
    private readonly MatrixKeyboardMap _keyboardMap;
    private bool _ctrlPressed;
    private bool _shiftPressed;
    private readonly HashSet<PcKey> _shiftKeys = [];

    public AtomBus(string profile = AtomProfile)
    {
        _is2k = string.Equals(profile, Atom2kProfile, StringComparison.OrdinalIgnoreCase);
        _ramSize = _is2k ? 0x0800 : 0x8000; // 2 KB or 32 KB RAM up to 0x7FFF
        _ram = new byte[0x8000]; // backing array up to 32 KB

        _ppi = new Ppi8255();
        _via = new Via6522();
        _via.Ca2OutputChanged += high =>
        {
            // Atom PL5: PA data, CA2 /STROBE, CA1 /ACK.
            if (!high)
            {
                PrinterByteWritten?.Invoke(_via.PortAOutput);
                _via.SetCa1(false);
                _via.SetCa1(true);
            }
        };
        _keyboardMap = BuildKeyboardMap();
    }

    public string Name => "Acorn Atom bus";
    public int RamSize => _is2k && _dosRom is not null ? _ramSize + 0x0C00 : _ramSize;
    public Mc6847Vdg Vdg => _vdg;
    public (int Width, int Height) FrameSize => (Mc6847Vdg.FrameWidth, Mc6847Vdg.FrameHeight);
    public long FrameVersion => _frameVersion;
    public int SampleRate => 22050;
    public int Columns => Mc6847Vdg.AlphanumericColumns;
    public int Rows => Mc6847Vdg.AlphanumericRows;
    public ReadOnlySpan<byte> TextCells => _textCells;
    public bool HasAudioStream => true;

    public void LoadUtilityRom(ReadOnlySpan<byte> rom)
    {
        rom.CopyTo(_utilityRom.AsSpan());
    }

    public void LoadBasicRom(ReadOnlySpan<byte> rom)
    {
        if (rom.Length == 0x2000)
        {
            // Standard 8 KB Acorn Atom abasic.ic20: 4 KB BASIC at 0xC000 + 4 KB MOS at 0xF000
            rom[..0x1000].CopyTo(_basicRom.AsSpan(0x0000, 0x1000));
            rom[0x1000..0x2000].CopyTo(_basicRom.AsSpan(0x3000, 0x1000));
            return;
        }

        if (rom.Length == 0x1000)
        {
            rom.CopyTo(_basicRom.AsSpan(0x3000, 0x1000));
            return;
        }

        rom[..Math.Min(rom.Length, _basicRom.Length)].CopyTo(_basicRom.AsSpan());
    }

    public void LoadProgram(ReadOnlySpan<byte> program, ushort address)
    {
        int start = address;
        for (int i = 0; i < program.Length && (start + i) < _ram.Length; i++)
        {
            _ram[start + i] = program[i];
        }
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    // Acorn's Atomic Theory and Practice (p. 196) maps the DOS buffers at $2000–$27FF.
    // The Disk Pack also extends BASIC text space from $3BFF through $3FFF.
    private bool IsRamAddress(ushort address) =>
        address < _ramSize || (_dosRom is not null
            && address is (>= 0x2000 and <= 0x27FF) or (>= 0x3C00 and <= 0x3FFF));

    public byte Read(ushort address)
    {
        if (Fdc is not null && address is >= 0x0A00 and <= 0x0A7F)
            return Fdc.Read((address & 4) != 0 ? 4 : address & 3);
        if (_dosRom is not null && address is >= 0xE000 and <= 0xEFFF)
            return _dosRom[address - 0xE000];
        if (address < 0x8000)
        {
            return IsRamAddress(address) ? _ram[address] : (byte)0xFF;
        }
        if (address >= 0x8000 && address <= 0x97FF)
        {
            return _vram[address - 0x8000];
        }
        if (address >= 0xA000 && address <= 0xAFFF)
        {
            return _utilityRom[address - 0xA000];
        }
        if (address >= 0xB000 && address <= 0xB003)
        {
            return _ppi.In((ushort)(address & 3));
        }
        if (address >= 0xB800 && address <= 0xB80F)
        {
            return _via.Read((uint)(address & 0x0F));
        }
        if (address >= 0xC000)
        {
            return _basicRom[address - 0xC000];
        }
        return 0xFF;
    }

    public byte Peek(ushort address) => Read(address);

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (Fdc is not null && address is >= 0x0A00 and <= 0x0A7F)
        {
            Fdc.Write((address & 4) != 0 ? 4 : address & 3, value);
            return;
        }
        if (address < 0x8000)
        {
            if (IsRamAddress(address))
            {
                _ram[address] = value;
            }
            return;
        }
        if (address >= 0x8000 && address <= 0x97FF)
        {
            _vram[address - 0x8000] = value;
            return;
        }
        if (address >= 0xB000 && address <= 0xB003)
        {
            switch (address & 3)
            {
                case 0: _ppiPortA = value; break;
                case 1: _ppiPortB = value; break;
                case 2: _ppiPortC = value; break;
                case 3:
                    _ppiControl = value;
                    if ((value & 0x80) != 0) _ppiPortC = 0;
                    else
                    {
                        int mask = 1 << ((value >> 1) & 7);
                        _ppiPortC = (byte)((value & 1) != 0 ? _ppiPortC | mask : _ppiPortC & ~mask);
                    }
                    break;
            }

            _ppi.Out((ushort)(address & 3), value);
            if ((address & 3) == 0)
            {
                UpdateKeyboardInputs();
            }
            return;
        }
        if (address >= 0xB800 && address <= 0xB80F)
        {
            _via.Write((uint)(address & 0x0F), value);
            return;
        }
    }

    public void Poke(ushort address, byte value) => Write(address, value);

    public ushort ReadWord(ushort address)
    {
        byte lo = Read(address);
        byte hi = Read((ushort)(address + 1));
        return (ushort)(lo | (hi << 8));
    }

    public void Reset()
    {
        _via.Reset();
        Fdc?.Reset();
        Cassette.Stop();
        TapeRecorder.Stop();
        _ppi.Reset();
        _frameCycle = 0;
        _ppi.SetPortCInput(7, true);
        _ppi.SetPortCInput(6, true); // REPT active-low
        UpdateKeyboardInputs();
    }

    public void Advance(long cycles)
    {
        Fdc?.Advance(cycles);
        _via.Advance(cycles);
        if (TapeRecorder.IsRecording)
        {
            long remaining = cycles;
            long phase = _cassetteClock;
            while (remaining > 0)
            {
                bool carrier = (phase * 4800 / ClockHz & 1) != 0;
                long nextEdge = ((phase * 4800 / ClockHz + 1) * ClockHz + 4799) / 4800;
                long step = Math.Min(remaining, nextEdge - phase);
                bool level = (_ppiPortC & 1) != 0 && ((_ppiPortC & 2) == 0 || carrier);
                TapeRecorder.Advance(step, level, true);
                phase = (phase + step) % ClockHz;
                remaining -= step;
            }
        }
        _cassetteClock = (_cassetteClock + cycles) % ClockHz;
        Cassette.Advance(cycles);
        _ppi.SetPortCInput(4, (_cassetteClock * 4800 / ClockHz & 1) != 0);
        _ppi.SetPortCInput(5, Cassette.Level);
        _frameCycle = (_frameCycle + cycles) % CyclesPerFrame;
        _ppi.SetPortCInput(7, _frameCycle < (CyclesPerFrame * 4) / 5);
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        // Only PA4..PA7 drive MC6847 mode pins; PA0..PA3 select keyboard column and must not toggle CSS.
        _vdg.SetMode((byte)(_ppiPortA & 0xF0));
        _vdg.RenderFullFrame(_vram, 0, 0x17FF);
        _vdg.CopyFrame(argb);
        Interlocked.Increment(ref _frameVersion);
        return _frameVersion;
    }

    public void SetKey(string keyName, bool pressed)
    {
        if (PcKeyParser.TryParse(keyName, out PcKey key))
        {
            _ = SetPcKey(key, PcKeyModifiers.None, pressed);
        }
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        if (key is PcKey.LeftCtrl or PcKey.RightCtrl)
        {
            _ctrlPressed = pressed;
            UpdateKeyboardInputs();
            return true;
        }

        if (key is PcKey.LeftShift or PcKey.RightShift)
        {
            if (pressed) _shiftKeys.Add(key); else _shiftKeys.Remove(key);
            _shiftPressed = _shiftKeys.Count != 0;
            UpdateKeyboardInputs();
            return true;
        }

        bool mapped = _keyboardMap.SetPcKey(key, modifiers, pressed);
        if (mapped)
        {
            if (pressed && (modifiers & PcKeyModifiers.Shift) != 0) _shiftKeys.Add(key);
            if (!pressed) _shiftKeys.Remove(key);
            _shiftPressed = _shiftKeys.Count != 0;
            UpdateKeyboardInputs();
        }
        return mapped;
    }

    public void ReleaseAllKeys()
    {
        _ctrlPressed = false;
        _shiftPressed = false;
        _shiftKeys.Clear();
        _keyboardMap.ReleaseAll();
        UpdateKeyboardInputs();
    }

    internal void SetRawKey(int col, int row, bool pressed)
    {
        if (col is >= 0 and < 10 && row is >= 0 and < 6)
        {
            _rawMatrixOverride[col, row] = pressed;
            UpdateKeyboardInputs();
        }
    }

    private readonly bool[,] _rawMatrixOverride = new bool[10, 6];

    private void UpdateKeyboardInputs()
    {
        int col = _ppiPortA & 0x0F;
        byte pb = 0xFF;
        if (col < 10)
        {
            for (int r = 0; r < 6; r++)
            {
                if (_keyboardMap.IsPressed(col, r) || _rawMatrixOverride[col, r])
                {
                    pb &= (byte)~(1 << r);
                }
            }
        }
        if (_ctrlPressed) pb &= unchecked((byte)~0x40);
        if (_shiftPressed) pb &= unchecked((byte)~0x80);
        _ppi.PortBInput = pb;
    }

    private MatrixKeyboardMap BuildKeyboardMap() =>
        new MatrixKeyboardMap(10, 6, (_, _, _) => UpdateKeyboardInputs())
            .Map(PcKey.Space, 9, 0)
            .Map(PcKey.OemOpenBrackets, 8, 0)
            .Map(PcKey.OemPipe, 7, 0)
            .Map(PcKey.OemCloseBrackets, 6, 0)
            .Map(PcKey.Escape, 5, 0)
            .Map(PcKey.Left, 3, 0).Map(PcKey.Right, 3, 0)
            .Map(PcKey.Up, 2, 0).Map(PcKey.Down, 2, 0)
            .Map(PcKey.Enter, 6, 1)
            .Map(PcKey.Backspace, 4, 1).Map(PcKey.Delete, 4, 1)
            .Map(PcKey.D0, 3, 1).Map(PcKey.D1, 2, 1).Map(PcKey.D2, 1, 1).Map(PcKey.D3, 0, 1)
            .Map(PcKey.D4, 9, 2).Map(PcKey.D5, 8, 2).Map(PcKey.D6, 7, 2).Map(PcKey.D7, 6, 2)
            .Map(PcKey.D8, 5, 2).Map(PcKey.D9, 4, 2)
            .Map(PcKey.OemSemicolon, 2, 2).Map(PcKey.OemComma, 1, 2).Map(PcKey.OemMinus, 0, 2)
            .Map(PcKey.OemQuestion, 8, 3).Map(PcKey.OemPeriod, 7, 3)
            .Map(PcKey.A, 6, 3).Map(PcKey.B, 5, 3).Map(PcKey.C, 4, 3).Map(PcKey.D, 3, 3)
            .Map(PcKey.E, 2, 3).Map(PcKey.F, 1, 3).Map(PcKey.G, 0, 3)
            .Map(PcKey.H, 9, 4).Map(PcKey.I, 8, 4).Map(PcKey.J, 7, 4).Map(PcKey.K, 6, 4)
            .Map(PcKey.L, 5, 4).Map(PcKey.M, 4, 4).Map(PcKey.N, 3, 4).Map(PcKey.O, 2, 4)
            .Map(PcKey.P, 1, 4).Map(PcKey.Q, 0, 4)
            .Map(PcKey.R, 9, 5).Map(PcKey.S, 8, 5).Map(PcKey.T, 7, 5).Map(PcKey.U, 6, 5)
            .Map(PcKey.V, 5, 5).Map(PcKey.W, 4, 5).Map(PcKey.X, 3, 5).Map(PcKey.Y, 2, 5)
            .Map(PcKey.Z, 1, 5)
            .MapChord(PcKey.D8, PcKeyModifiers.Shift, 3, 2);

    public int ReadSamples(Span<short> destination)
    {
        destination.Clear();
        return destination.Length;
    }

    public AtomBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_vram.Clone(),
        (byte[])_utilityRom.Clone(),
        (byte[])_basicRom.Clone(),
        _ppiPortA,
        _ppiPortB,
        _ppiPortC,
        _ppiControl,
        _via.CaptureState(),
        Cassette.Capture(),
        _cassetteClock,
        _dosRom is null ? null : (byte[])_dosRom.Clone(),
        Fdc?.CaptureState(),
        TapeRecorder.Capture());

    public void RestoreState(AtomBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram.AsSpan());
        snapshot.Vram.CopyTo(_vram.AsSpan());
        snapshot.UtilityRom.CopyTo(_utilityRom.AsSpan());
        snapshot.BasicRom.CopyTo(_basicRom.AsSpan());
        _ppiPortA = snapshot.PpiPortA;
        _ppiPortB = snapshot.PpiPortB;
        _ppiPortC = snapshot.PpiPortC;
        _ppiControl = snapshot.PpiControl;
        _via.RestoreState(snapshot.Via);
        _cassetteClock = snapshot.CassetteClock;
        if (snapshot.DosRom is { } dos)
        {
            AttachDiskController(dos);
            if (snapshot.Fdc is { } fdc) Fdc!.RestoreState(fdc);
        }
        else DetachDiskController();
        if (snapshot.Cassette is not null) Cassette.Restore(snapshot.Cassette);
        if (snapshot.TapeRecording is { } recording) TapeRecorder.Restore(recording);
    }
}
