using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.CoCo;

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
    Via6522State Via);

public sealed class AtomBus : IBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability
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
    private readonly Via6522 _via;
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

    public AtomBus(string profile = AtomProfile)
    {
        _is2k = string.Equals(profile, Atom2kProfile, StringComparison.OrdinalIgnoreCase);
        _ramSize = _is2k ? 0x0800 : 0x8000; // 2 KB or 32 KB RAM up to 0x7FFF
        _ram = new byte[0x8000]; // backing array up to 32 KB

        _ppi = new Ppi8255();
        _via = new Via6522();
    }

    public string Name => "Acorn Atom bus";
    public int RamSize => _ramSize;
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

    public byte Read(ushort address)
    {
        if (address < 0x8000)
        {
            return address < _ramSize ? _ram[address] : (byte)0xFF;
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
        if (address < 0x8000)
        {
            if (address < _ramSize)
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
                case 3: _ppiControl = value; break;
            }

            _ppi.Out((ushort)(address & 3), value);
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
        _ppi.Reset();
        _frameCycle = 0;
        _ppi.SetPortCInput(7, true);
    }

    public void Advance(long cycles)
    {
        _via.Advance(cycles);
        _frameCycle = (_frameCycle + cycles) % CyclesPerFrame;
        _ppi.SetPortCInput(7, _frameCycle < (CyclesPerFrame * 4) / 5);
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        _vdg.SetMode(_ppiPortA);
        _vdg.RenderFullFrame(_vram, 0, 0x17FF);
        _vdg.CopyFrame(argb);
        Interlocked.Increment(ref _frameVersion);
        return _frameVersion;
    }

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
        _ppiPortC,
        _via.CaptureState());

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
    }
}
