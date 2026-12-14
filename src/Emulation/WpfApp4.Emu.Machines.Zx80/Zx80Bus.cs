using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// ZX80 memory and I/O bus: 4 KB ROM at 0x0000, 1 KB RAM at 0x4000 with the same RAM mirrored
/// across the whole upper address space (docs/machines zx80 memory map: "the same RAM is mirrored
/// at 0x8000"), the M1 opcode-fetch observer that turns display-file bytes into NOPs, and the
/// partial-decode I/O ports (real hardware decodes only A0 and the row-select high byte).
///
/// <para><b>Data reads vs execution.</b> Every read at 0x4000 and above resolves through the same
/// 1 KB RAM (masked with 0x3FF), so D-FILE data reads go through 0x4000+ and the ROM's display
/// routine executes through the 0x8000+ mirror — both see identical bytes, which is what the real
/// mirrored wiring gives. The one behavioural difference between the two ranges is injected here:
/// an M1 fetch from the mirror of a display byte (bit 6 clear) is replaced with a NOP by a
/// transient bus write (<see cref="BeforeOpcodeFetch"/> writes 0x00 into the fetched slot,
/// <see cref="AfterOpcodeFetch"/> puts the original byte back), so data reads never observe the
/// substitution. A byte with bit 6 set is left alone and really executes — the ZX80 newline
/// character code 0x76 doubles as the Z80 HALT opcode by deliberate design.</para>
/// </summary>
// perf-reviewed 2026-12-13: flat arrays, masked reads/writes, no per-access allocations; the M1
// fetch pair writes/restores one byte in place. Measured via Zx80PerformanceTests (Release):
// 1.7 ms per 65k-cycle frame (12x real time), hot path best-of-five allocates 0 bytes.
public sealed class Zx80Bus : IBus, IZ80OpcodeFetchObserver, IDevice
{
    public const ushort RomStart = 0x0000;
    public const ushort RamStart = 0x4000;
    public const int RamSize = 1024;
    public const int RomSize = 4096;
    private const int RamMask = RamSize - 1;
    /// <summary>Opcode fetched from the display-file mirror with bit 6 clear executes as NOP.</summary>
    private const byte NopOpcode = 0x00;

    private readonly byte[] _rom;
    private readonly byte[] _ram = new byte[RamSize];
    // The transient NOP injection: offset and original byte of the slot currently being fetched.
    private int _injectedOffset = -1;
    private byte _injectedByte;

    public Zx80Bus(byte[] romBytes)
    {
        ArgumentNullException.ThrowIfNull(romBytes);
        if (romBytes.Length != RomSize)
        {
            throw new ArgumentException($"The ZX80 ROM image must be {RomSize} bytes.", nameof(romBytes));
        }

        _rom = (byte[])romBytes.Clone();
        Ula = new Zx80Ula(_rom, _ram, this);
        Keyboard = new Zx80Keyboard();
        Display = new Zx80Display();
        Ports = new Zx80Ports(Keyboard);
    }

    public Zx80Ula Ula { get; }

    public Zx80Keyboard Keyboard { get; }

    public Zx80Display Display { get; }

    public Zx80Ports Ports { get; }

    /// <summary>The CPU core the video fetch observer reads the I register from; set by <see cref="Zx80Machine.Create"/>.</summary>
    public CpuZ80? Cpu { get; private set; }

    internal void AttachCpu(CpuZ80 cpu) => Cpu = cpu;

    public string Name => "ZX80 bus";

    public void Reset()
    {
        Array.Clear(_ram);
        Ula.Reset();
        Display.Reset();
        Ports.Reset();
    }

    public void Advance(long cycles)
    {
        // Nothing in the ZX80 keeps time between instructions in this scope (no tape deck): the
        // display rhythm comes from the ROM's own HALT loop, driven by the machine's CPU pump.
    }

    /// <summary>ROM below 0x4000 (0xFF past the 4 KB image, as on unpopulated hardware), the 1 KB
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
    /// including writes through the 0x8000+ mirror, which alias to the same bytes.</summary>
    public void Write(uint address, byte value)
    {
        if (address >= RamStart)
        {
            _ram[(int)((address - RamStart) & RamMask)] = value;
        }
    }

    /// <summary>M1 fetch from the display-file mirror (0x8000+): a byte with bit 6 clear is
    /// display data — render its glyph row, then substitute a NOP through a transient bus write;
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

    /// <summary>Puts the original display byte back, so data reads through 0x4000+ never see the NOP.</summary>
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

    /// <summary>Captures everything a save state keeps (CPU, RAM, keyboard, ULA). Call on an
    /// instruction boundary — the Z80 core refuses a snapshot mid-instruction.</summary>
    public Zx80MachineState CaptureState(long totalCycles) => new(
        Zx80MachineState.CurrentVersion,
        totalCycles,
        Cpu!.Capture(),
        (byte[])_ram.Clone(),
        Keyboard.CaptureState(),
        Ula.CaptureState());

    /// <summary>Applies a save state; the machine keeps running from it afterwards.</summary>
    public void RestoreState(Zx80MachineState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.IsValid)
        {
            throw new InvalidDataException("Invalid ZX80 save state.");
        }

        Cpu!.Restore(state.Cpu);
        state.Ram.CopyTo(_ram, 0);
        Keyboard.RestoreState(state.KeyRows);
        Ula.RestoreState(state.Ula);
    }
}
