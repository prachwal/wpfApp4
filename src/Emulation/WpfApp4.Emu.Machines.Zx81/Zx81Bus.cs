using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.ZxCassette;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// ZX81 memory and I/O bus: 8 KB ROM at 0x0000, RAM at 0x4000 sized by the memory profile, the M1
/// opcode-fetch observer that turns display-file bytes into NOPs, and the partial-decode I/O ports
/// (real hardware decodes only a couple of low address bits plus the row-select high byte).
///
/// <para><b>The aliasing is the ZX81's load-bearing difference from the ZX80.</b> The ROM's boot-time
/// RAM-CHECK routine sizes the RAM by filling from 0x4000 upward and then walking back down reading
/// what it wrote, relying on the RAM's own address decoding to stop the walk: past the physical RAM
/// the probe reads back garbage (0xFF — the floating bus on unpopulated addresses) and RAMTOP lands
/// there. This bus resolves every read at 0x4000 and above through the one canonical array with the
/// profile's rule below — no flat 64 KB copy to keep coherent (the source machine needed a
/// dirty-byte propagation pass because its CPU fetched M1 from a flat array; here the CPU reads
/// through the bus, so one array is the whole story).</para>
///
/// <para><b>Memory profiles and their real wiring.</b> 1 KB (the unexpanded machine: the internal
/// RAM's chip select follows A14 alone, so the same kilobyte answers across the whole 0x4000-0xFFFF
/// range), 16 KB (the RAM pack: 16 KB of real RAM at 0x4000-0x7FFF; 0x8000-0xFFFF is outside the
/// pack's decode and reads 0xFF like any unpopulated address — the ROM's boot RAM-CHECK stops there,
/// which is how RAMTOP lands at 0x8000) and 56 KB (the unofficial Memopak-class pack: 0x4000-0xFFFF
/// fully populated, no mirroring and no hole — the pack's "56 KB" name counts the whole RAM span
/// above the 8 KB ROM, 8+56 = 64). The ROM's RAM-CHECK discovers the size at boot, so a bigger
/// profile just boots with a higher RAMTOP; the stock ROM's fill loop itself caps at 16 KB, so the
/// 56 KB profile boots with the same RAMTOP as 16 KB and the extra span is there for software that
/// pokes past RAMTOP itself (Memopak-class extensions moved the display file and RAMTOP up on real
/// hardware).</para>
///
/// <para><b>Data reads vs execution.</b> The ROM's display setup loads the D-FILE pointer and does
/// <c>SET 7,H</c> (ROM 0x0074-0x0076), so the display routine executes the display file as code
/// through the 0xC000+ mirror at every RAM size. That mirror is the ULA's doing, not the RAM's: on
/// an M1 fetch at 0x8000+ the ULA serves the byte from the same-offset real RAM address (bit 15
/// masked off) and the CPU sees a NOP instead of the display byte — see
/// <see cref="BeforeOpcodeFetch"/>, which reads the display byte through that ULA view while
/// ordinary data reads keep the profile's real RAM mapping. A byte with bit 6 set is left alone and
/// really executes — the ZX81 newline character code 0x76 doubles as the Z80 HALT opcode by
/// deliberate design.</para>
///
/// <para><b>Cassette.</b> The deck rides the machine's device list at the 1 MHz tape clock
/// (<see cref="Zx81Machine"/>'s <c>MachineTiming</c>); the ports see its EAR/MIC lines and the pump
/// drives its motor from the ROM's SAVE/LOAD PC range.</para>
/// </summary>
// perf-reviewed 2026-02-14: flat arrays, masked reads/writes, no per-access allocations; the M1
// fetch pair writes/restores one byte in place and the NMI/R-wrap pump reads registers through
// direct core accessors. Measured via Zx81PerformanceTests (Release): 1.918 ms per 65k-cycle frame
// (20x real time, NMI loop ROM), hot path best-of-five allocates 0 bytes.
public sealed class Zx81Bus : IBus, IZ80OpcodeFetchObserver, IDevice
{
    public const ushort RomStart = 0x0000;
    public const ushort RamStart = 0x4000;

    /// <summary>The unexpanded machine's 1 KB — the default profile.</summary>
    public const int RamSize = 1024;

    /// <summary>The 16 KB RAM pack.</summary>
    public const int Ram16K = 16384;

    /// <summary>The Memopak-class pack: the whole 0x4000-0xFFFF span above the 8 KB ROM.</summary>
    public const int Ram56K = 0xC000;

    public const int RomSize = 8192;

    /// <summary>The ULA's M1-fetch view: the display byte lives at the same address with bit 15
    /// masked off (the ROM's display mirror lands at 0xC000+ for a D-FILE in 0x4000-0x7FFF).</summary>
    private const uint UlaFetchMirrorMask = 0x7FFF;

    /// <summary>Opcode fetched from the display-file mirror with bit 6 clear executes as NOP.</summary>
    private const byte NopOpcode = 0x00;

    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly int _ramMask;
    private readonly bool _packWithHole;

    // The transient NOP injection: offset and original byte of the slot currently being fetched.
    private int _injectedOffset = -1;
    private byte _injectedByte;

    public Zx81Bus(byte[] romBytes, int ramBytes = RamSize)
    {
        ValidateRam(ramBytes);
        ArgumentNullException.ThrowIfNull(romBytes);
        if (romBytes.Length != RomSize)
        {
            throw new ArgumentException($"The ZX81 ROM image must be {RomSize} bytes.", nameof(romBytes));
        }

        _rom = (byte[])romBytes.Clone();
        _ram = new byte[ramBytes];
        _ramMask = ramBytes - 1;
        // The 16 KB pack decodes A14 only for its first half: 0x8000-0xFFFF is outside the pack.
        _packWithHole = ramBytes == Ram16K;
        Ula = new Zx81Ula(_rom, _ram, this);
        Keyboard = new Zx81Keyboard();
        Display = new Zx81Display();
        Tape = new ZxCassetteTape();
        // The EAR line is gated on the transport like in the source machine's ZX81 (no tape, motor
        // off or past the end → bit 7 low, the same no-deck default this bus has always shown).
        Ports = new Zx81Ports(Keyboard, Ula, () => Tape.MotorRunning && !Tape.AtEnd && Tape.ReadSignal(), Tape.WriteSignal);
    }

    /// <summary>1 KB, 16 KB and the Memopak-class span; other sizes are a wiring mistake.</summary>
    public static void ValidateRam(int ramBytes)
    {
        if (ramBytes is not (RamSize or Ram16K or Ram56K))
        {
            throw new ArgumentException($"The ZX81 RAM must be {RamSize}, {Ram16K} or {Ram56K} bytes.", nameof(ramBytes));
        }
    }

    public int RamBytes => _ram.Length;

    /// <summary>The ROM image — the character generator the ULA and the screen reader use lives in it.</summary>
    public ReadOnlySpan<byte> Rom => _rom;

    public Zx81Ula Ula { get; }

    public Zx81Keyboard Keyboard { get; }

    public Zx81Display Display { get; }

    public Zx81Ports Ports { get; }

    /// <summary>The cassette deck (EAR/MIC lines wired into <see cref="Ports"/>; the deck ticks at the 1 MHz tape clock from the machine's device list, the pump drives its motor).</summary>
    public ZxCassetteTape Tape { get; }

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
        // reset above); the ZX80's SyncActive signal does not exist here. The source machine's
        // Reset also stops and rewinds the deck (a machine reset does not eject it).
        Tape.Reset();
    }

    public void Advance(long cycles)
    {
        // The cassette deck ticks from the machine's device list at the 1 MHz tape clock; both
        // video tiers ride the machine's CPU pump (NMI every 207 T, INT on the R wrap).
    }

    /// <summary>ROM below 0x4000 (0xFF past the 8 KB image, as on unpopulated hardware). Above it
    /// the profile's real RAM: the 1 KB machine mirrors its kilobyte across the whole range, the 16
    /// KB pack answers only 0x4000-0x7FFF and everything past 0x8000 reads 0xFF like unpopulated
    /// hardware (that is where the boot RAM-CHECK stops, giving RAMTOP 0x8000), and the 56 KB
    /// Memopak-class pack answers the whole span with no hole and no mirror.</summary>
    public byte Read(uint address)
    {
        if (address < RamStart)
        {
            return address < (uint)_rom.Length ? _rom[(int)address] : (byte)0xFF;
        }

        if (_packWithHole && address >= 0x8000)
        {
            return 0xFF;
        }

        int offset = (int)(address - RamStart);
        if (offset >= _ram.Length)
        {
            offset &= _ramMask; // the 1 KB machine's internal RAM answers across the whole upper range
        }

        return _ram[offset];
    }

    /// <summary>Writes below 0x4000 (ROM) are ignored; the 1 KB machine aliases every write across
    /// the upper range onto its kilobyte, the 16 KB pack takes writes only at 0x4000-0x7FFF and
    /// drops the ones past 0x8000 into the unpopulated hole, and the 56 KB pack takes the whole
    /// span.</summary>
    public void Write(uint address, byte value)
    {
        if (address < RamStart || (_packWithHole && address >= 0x8000))
        {
            return;
        }

        int offset = (int)(address - RamStart);
        if (offset >= _ram.Length)
        {
            offset &= _ramMask; // the 1 KB machine's internal RAM answers across the whole upper range
        }

        _ram[offset] = value;
    }

    /// <summary>M1 fetch from the display-file mirror (0x8000+): the ULA serves the byte from the
    /// same-offset real RAM address (bit 15 masked), so a display byte (bit 6 clear) is rendered as
    /// a glyph row and substituted with a NOP through a transient write; a byte with bit 6 set is a
    /// real opcode and executes (0x76 = HALT/newline ends the line). Ordinary data reads keep the
    /// profile's real RAM mapping — the mirror is execution-only, the ULA's doing. The restore runs
    /// immediately after the single opcode read (the observer wraps nothing else), so the next
    /// instruction never sees the substitution.</summary>
    public void BeforeOpcodeFetch(ushort address)
    {
        if (address < 0x8000)
        {
            return; // ordinary ROM/RAM code, nothing to substitute
        }

        uint mirror = address & UlaFetchMirrorMask;
        if (mirror < RamStart)
        {
            return; // the mirror window reaches back into the ROM — execute normally
        }

        int offset = (int)(mirror - RamStart);
        if (offset >= _ram.Length)
        {
            offset &= _ramMask; // the 1 KB machine's kilobyte answers through any mirror
        }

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

        if (state.Ram.Length != _ram.Length)
        {
            throw new InvalidDataException($"The save state holds {state.Ram.Length} bytes of RAM; this machine has {_ram.Length}.");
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
