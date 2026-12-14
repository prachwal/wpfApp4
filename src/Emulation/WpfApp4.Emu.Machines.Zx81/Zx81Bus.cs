using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// ZX81 memory and I/O bus: 8 KB ROM at 0x0000, 1 KB RAM at 0x4000 with that same RAM mirrored
/// across the whole 0x4000-0xFFFF range for <b>every</b> access, the M1 opcode-fetch observer that
/// turns display-file bytes into NOPs, and the partial-decode I/O ports (real hardware decodes only
/// a couple of low address bits plus the row-select high byte).
///
/// <para><b>The mirror is the ZX81's load-bearing difference from the ZX80.</b> The ROM's boot-time
/// RAM-CHECK routine sizes the RAM by writing a probe byte from a high address downward and reading
/// it back, relying entirely on address wraparound: past the physical 1 KB the probe must alias
/// onto a byte the fill phase already touched. This bus resolves every read at 0x4000 and above
/// through the one canonical 1 KB array (<c>(address - RamStart) &amp; 0x3FF</c>), so the aliasing
/// is genuine everywhere and RAMTOP comes out right — no flat 64 KB copy to keep coherent (the
/// source machine needed a dirty-byte propagation pass because its CPU fetched M1 from a flat
/// array; here the CPU reads through the bus, so one array is the whole story).</para>
///
/// <para><b>Data reads vs execution.</b> An M1 fetch from the mirror of a display byte (bit 6 clear)
/// is replaced with a NOP by a transient write (<see cref="BeforeOpcodeFetch"/> writes 0x00 into the
/// fetched slot, <see cref="AfterOpcodeFetch"/> puts the original byte back). Because the mirrors
/// are computed from the one canonical array, the transient write is visible through every mirror
/// for the duration of the window — and the restore, which runs immediately after the single
/// opcode read (the observer wraps nothing else), returns RAM and all mirrors to their previous
/// bytes atomically, before the next instruction can read or propagate anything.</para>
/// </summary>
// perf-reviewed 2026-12-13: flat arrays, masked reads/writes, no per-access allocations; the M1
// fetch pair writes/restores one byte in place and the NMI/R-wrap pump reads registers through
// direct core accessors. Measured via Zx81PerformanceTests (Release): 1.918 ms per 65k-cycle frame
// (20x real time, NMI loop ROM), hot path best-of-five allocates 0 bytes.
public sealed class Zx81Bus : IBus, IZ80OpcodeFetchObserver, IDevice
{
    public const ushort RomStart = 0x0000;
    public const ushort RamStart = 0x4000;
    public const int RamSize = 1024;
    public const int RomSize = 8192;
    private const int RamMask = RamSize - 1;
    /// <summary>Opcode fetched from the display-file mirror with bit 6 clear executes as NOP.</summary>
    private const byte NopOpcode = 0x00;

    private readonly byte[] _rom;
    private readonly byte[] _ram = new byte[RamSize];
    // The transient NOP injection: offset and original byte of the slot currently being fetched.
    private int _injectedOffset = -1;
    private byte _injectedByte;

    public Zx81Bus(byte[] romBytes)
    {
        ArgumentNullException.ThrowIfNull(romBytes);
        if (romBytes.Length != RomSize)
        {
            throw new ArgumentException($"The ZX81 ROM image must be {RomSize} bytes.", nameof(romBytes));
        }

        _rom = (byte[])romBytes.Clone();
        Ula = new Zx81Ula(_rom, _ram, this);
        Keyboard = new Zx81Keyboard();
        Display = new Zx81Display();
        Ports = new Zx81Ports(Keyboard, Ula);
    }

    public Zx81Ula Ula { get; }

    public Zx81Keyboard Keyboard { get; }

    public Zx81Display Display { get; }

    public Zx81Ports Ports { get; }

    /// <summary>The CPU core the video fetch observer reads the I register from; set by <see cref="Zx81Machine.Create"/>.</summary>
    public CpuZ80? Cpu { get; private set; }

    /// <summary>The interrupt pump, which owns the NMI-tier cycle accumulator folded into the save
    /// state; set by <see cref="Zx81Machine.Create"/>.</summary>
    public Zx81CpuPump? Pump { get; private set; }

    internal void AttachCpu(CpuZ80 cpu) => Cpu = cpu;

    internal void AttachPump(Zx81CpuPump pump) => Pump = pump;

    public string Name => "ZX81 bus";

    public void Reset()
    {
        Array.Clear(_ram);
        Ula.Reset();
        Display.Reset();
        // The ports hold no state of their own (the keyboard matrix and the ULA's NMI flag are
        // reset above); the ZX80's SyncActive signal does not exist here.
    }

    public void Advance(long cycles)
    {
        // Nothing in the ZX81 keeps time between instructions in this scope (no tape deck): both
        // video tiers ride the machine's CPU pump (NMI every 207 T, INT on the R wrap).
    }

    /// <summary>ROM below 0x4000 (0xFF past the 8 KB image, as on unpopulated hardware), the 1 KB
    /// RAM — mirrored across 0x4000-0xFFFF — above it.</summary>
    public byte Read(uint address)
    {
        if (address < RamStart)
        {
            return address < (uint)_rom.Length ? _rom[(int)address] : (byte)0xFF;
        }

        return _ram[(int)((address - RamStart) & RamMask)];
    }

    /// <summary>Writes below 0x4000 (ROM) are ignored; everything above lands in the 1 KB RAM,
    /// including writes through any mirror, which alias to the same bytes.</summary>
    public void Write(uint address, byte value)
    {
        if (address >= RamStart)
        {
            _ram[(int)((address - RamStart) & RamMask)] = value;
        }
    }

    /// <summary>M1 fetch from the display-file mirror (0x8000+): a byte with bit 6 clear is
    /// display data — render its glyph row, then substitute a NOP through a transient write;
    /// a byte with bit 6 set is a real opcode and executes (0x76 = HALT/newline ends the line).</summary>
    public void BeforeOpcodeFetch(ushort address)
    {
        if (address < 0x8000)
        {
            return; // ordinary ROM/RAM code, nothing to substitute
        }

        int offset = address & RamMask;
        byte realByte = _ram[offset];
        if ((realByte & 0x40) != 0)
        {
            return; // a real opcode, not display data
        }

        _injectedOffset = offset;
        _injectedByte = realByte;
        _ram[offset] = NopOpcode;
        Ula.CollectDisplayByte(realByte);
    }

    /// <summary>Puts the original display byte back — RAM and every mirror — before the next
    /// instruction can read anything, so data reads through 0x4000+ never see the NOP.</summary>
    public void AfterOpcodeFetch(ushort address)
    {
        if (_injectedOffset < 0)
        {
            return;
        }

        _ram[_injectedOffset] = _injectedByte;
        _injectedOffset = -1;
    }

    /// <summary>Character generator page: wherever the ROM software pointed the I register,
    /// 512-byte aligned — <c>(I &lt;&lt; 8) &amp; 0xFE00</c>. Read through the preallocated
    /// <see cref="CpuZ80.Registers"/> snapshot (index 20 = I): the string-keyed
    /// <see cref="CpuZ80.GetRegister"/> would put a case-conversion on every display fetch.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ushort CharacterPage()
    {
        System.Collections.Generic.IReadOnlyList<WpfApp4.Emu.Abstractions.Debugging.RegisterValue>? registers = Cpu?.Registers;
        byte i = registers is null ? (byte)0 : (byte)registers[20].Value;
        return (ushort)((i << 8) & 0xFE00);
    }

    /// <summary>Captures everything a save state keeps (CPU, RAM, keyboard, ULA, NMI pump). Call on
    /// an instruction boundary — the Z80 core refuses a snapshot mid-instruction.</summary>
    public Zx81MachineState CaptureState(long totalCycles) => new(
        Zx81MachineState.CurrentVersion,
        totalCycles,
        Cpu!.Capture(),
        (byte[])_ram.Clone(),
        Keyboard.CaptureState(),
        Pump?.NmiCycleAccumulator ?? 0,
        Ula.CaptureState());

    /// <summary>Applies a save state; the machine keeps running from it afterwards.</summary>
    public void RestoreState(Zx81MachineState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.IsValid)
        {
            throw new InvalidDataException("Invalid ZX81 save state.");
        }

        Cpu!.Restore(state.Cpu);
        state.Ram.CopyTo(_ram, 0);
        Keyboard.RestoreState(state.KeyRows);
        Ula.RestoreState(state.Ula);
        if (Pump is not null)
        {
            Pump.NmiCycleAccumulator = state.NmiCycleAccumulator;
        }
    }
}
