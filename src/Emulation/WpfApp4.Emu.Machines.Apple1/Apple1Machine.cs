using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Machines.Apple1;

/// <summary>
/// ROM images of one machine. Only the monitor is mandatory: 256 bytes at $FF00, or a 4 KiB image at $F000 such as
/// the Krusader assembler, which brings its own monitor and vectors.
/// </summary>
public sealed record Apple1Roms(byte[] Monitor, byte[]? IntegerBasic = null, byte[]? CassetteProm = null);

/// <summary>
/// The 1976 Apple I: 6502 at 1.022727 MHz, 4 KiB RAM at $0000 (more with memory cards) and 4 KiB at $E000 (where Integer BASIC was loaded
/// from tape), the PIA at $D010, the cassette interface at $C000 and a 256-byte monitor at $FF00.
/// </summary>
public sealed class Apple1Machine
{
    public const int ClockHz = 1_022_727;
    public const int RamBankLength = 0x1000;
    public const ushort HighRamStart = 0xE000;
    public const int MonitorLength = 0x100;
    public const int LargeMonitorLength = 0x1000;
    public const int DefaultRamKb = 4;
    public const int BasicLength = 0x1000;
    public const int PromLength = 0x100;

    private const ushort AciStart = 0xC000;
    private const ushort PromStart = 0xC100;
    private const ushort PiaStart = 0xD010;

    private Apple1Machine(Machine machine, ApplePiaTerminal terminal, Apple1CassetteInterface cassette, int ramKb)
    {
        RamKb = ramKb;
        Machine = machine;
        Terminal = terminal;
        Cassette = cassette;
    }

    /// <summary>RAM sizes at $0000. 48 KiB reaches the cassette interface at $C000.</summary>
    public static IReadOnlyList<int> RamSizesKb { get; } = [4, 8, 16, 32, 48];

    public int RamKb { get; }

    public int LowRamLength => RamKb * 1024;

    public Machine Machine { get; }

    public ApplePiaTerminal Terminal { get; }

    public Apple1CassetteInterface Cassette { get; }

    /// <summary>Cold start. Pass the previous cassette interface to keep its tape across a power cycle.</summary>
    public static Apple1Machine Create(
        Apple1Roms roms, Apple1CassetteInterface? cassette = null, int displayBusyCycles = ApplePiaTerminal.FieldCycles,
        int ramKb = DefaultRamKb)
    {
        ArgumentNullException.ThrowIfNull(roms);
        if (!RamSizesKb.Contains(ramKb))
        {
            throw new ArgumentOutOfRangeException(nameof(ramKb), ramKb, "Unsupported RAM size.");
        }

        if (roms.Monitor is not { Length: MonitorLength or LargeMonitorLength })
        {
            throw new ArgumentException("The monitor ROM must be 256 bytes or 4 KiB.", nameof(roms));
        }

        ApplePiaTerminal terminal = new(displayBusyCycles);
        cassette ??= new Apple1CassetteInterface();

        MemoryMapBuilder map = new MemoryMapBuilder()
            .Ram(0, (uint)(ramKb * 1024))
            .Ram(HighRamStart, RamBankLength)
            .Device(AciStart, 0x100, cassette)
            .Device(PiaStart, 4, terminal)
            .Rom((uint)(0x10000 - roms.Monitor.Length), roms.Monitor.ToArray());
        if (roms.CassetteProm is not null)
        {
            RequireLength(roms.CassetteProm, PromLength, nameof(roms));
            _ = map.Rom(PromStart, roms.CassetteProm.ToArray());
        }

        // Not a conditional expression: "x is null ? null : array" would turn null into an empty, non-null memory.
        cassette.Prom = null;
        if (roms.CassetteProm is { } image)
        {
            cassette.Prom = image.ToArray();
        }

        CompiledMemoryMap bus = map.Build();
        if (roms.IntegerBasic is not null)
        {
            RequireLength(roms.IntegerBasic, BasicLength, nameof(roms));
            for (int i = 0; i < roms.IntegerBasic.Length; i++)
            {
                bus.Write((uint)(HighRamStart + i), roms.IntegerBasic[i]);
            }
        }

        Machine machine = new(new Cpu6502(bus), bus, [terminal, cassette], new MachineTiming(ClockHz));
        machine.Reset();
        return new Apple1Machine(machine, terminal, cassette, ramKb);
    }

    /// <summary>The RESET key: CPU and PIA restart, RAM and the screen survive.</summary>
    public void Reset() => Machine.Reset();

    /// <summary>
    /// Side-effect free read for debuggers: an access to the cassette interface would toggle the tape output
    /// (it reads 0), and a PIA data read would consume a key.
    /// </summary>
    public byte Peek(ushort address) => address switch
    {
        >= AciStart and < PromStart => 0,
        >= PiaStart and < PiaStart + 4 => Terminal.Peek((uint)(address - PiaStart)),
        _ => Machine.Bus.Read(address),
    };

    private static void RequireLength(byte[] image, int length, string name)
    {
        if (image is null || image.Length != length)
        {
            throw new ArgumentException($"The ROM image must be exactly {length} bytes.", name);
        }
    }
}
