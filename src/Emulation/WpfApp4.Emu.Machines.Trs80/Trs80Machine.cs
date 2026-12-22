using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>A selectable firmware: the user's Level II ROM or the built-in demo.</summary>
public sealed record Trs80Profile(string Id, string DisplayName, bool NeedsLevel2Rom)
{
    public static IReadOnlyList<Trs80Profile> All { get; } =
    [
        new("trs80-level2", "Model I · Level II BASIC", true),
        new("trs80-demo", "Model I · demo (no ROM)", false),
    ];

    public static Trs80Profile? FindById(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// TRS-80 Model I: Z80 at 1.7734 MHz, 12 KiB ROM, RAM from $4000, the keyboard matrix, 64x16 video and the cassette
/// port. The keyboard unit holds 4 or 16 KiB; the optional Expansion Interface adds up to 32 KiB more, the floppy
/// drives and the 40 Hz clock.
/// </summary>
public sealed class Trs80Machine
{
    public const int ClockHz = 1_773_400;
    public const int RomLength = 0x3000;
    public const ushort RamStart = 0x4000;
    public const int DefaultRamKb = 48;

    /// <summary>Most RAM the keyboard unit holds by itself.</summary>
    public const int MaximumRamWithoutInterfaceKb = 16;
    private const ushort KeyboardStart = 0x3800;
    private const ushort VideoStart = 0x3C00;

    private readonly CpuZ80 _cpu;

    private Trs80Machine(
        Machine machine, CpuZ80 cpu, Trs80Keyboard keyboard, Trs80Video video,
        Trs80CassettePort cassette, Trs80ExpansionInterface disk, int ramKb, bool hasExpansionInterface)
    {
        HasExpansionInterface = hasExpansionInterface;
        Machine = machine;
        _cpu = cpu;
        Keyboard = keyboard;
        Video = video;
        Cassette = cassette;
        Disk = disk;
        RamKb = ramKb;
    }

    public static IReadOnlyList<int> RamSizesKb { get; } = [4, 16, 32, 48];

    public Machine Machine { get; }

    public Trs80Keyboard Keyboard { get; }

    public Trs80Video Video { get; }

    public Trs80CassettePort Cassette { get; }

    /// <summary>The Expansion Interface with its drives; the computer only sees it when it is connected.</summary>
    public Trs80ExpansionInterface Disk { get; }

    public bool HasExpansionInterface { get; }

    public int RamKb { get; }

    public static Trs80Machine Create(MachineConfiguration configuration, byte[] rom,
        Trs80CassettePort? cassette = null, Trs80ExpansionInterface? disk = null)
    {
        if (!new ConfigurationValidator(Trs80Configurations.Catalog).Validate(configuration).IsValid)
            throw new ArgumentException("Invalid TRS-80 configuration.", nameof(configuration));
        return Create(rom, (int)configuration.NumberParameter(MachineConfiguration.RamParameter)!.Value, cassette, disk, configuration.Parameter("expansion") == "on");
    }

    /// <summary>Cold start. Pass the previous cassette port and disk interface to keep tape and disk.</summary>
    public static Trs80Machine Create(
        byte[] rom, int ramKb = DefaultRamKb, Trs80CassettePort? cassette = null, Trs80ExpansionInterface? disk = null,
        bool expansionInterface = true)
    {
        if (rom is not { Length: RomLength })
        {
            throw new ArgumentException("The ROM must be exactly 12 KiB.", nameof(rom));
        }

        if (!RamSizesKb.Contains(ramKb))
        {
            throw new ArgumentOutOfRangeException(nameof(ramKb), ramKb, "Unsupported RAM size.");
        }

        if (!expansionInterface && ramKb > MaximumRamWithoutInterfaceKb)
        {
            throw new ArgumentOutOfRangeException(nameof(ramKb), ramKb, "More than 16 KiB needs the Expansion Interface.");
        }

        Trs80Keyboard keyboard = new();
        Trs80Video video = new();
        cassette ??= new Trs80CassettePort();
        disk ??= new Trs80ExpansionInterface();

        MemoryMapBuilder map = new MemoryMapBuilder()
            .Rom(0, rom.ToArray())
            .Device(KeyboardStart, 0x400, new MirroredKeyboard(keyboard))
            .Device(VideoStart, Trs80Video.MemoryLength, video)
            .Ram(RamStart, (uint)(ramKb * 1024));
        if (expansionInterface)
        {
            _ = map.Device(Trs80ExpansionInterface.BaseAddress, Trs80ExpansionInterface.Length, disk);
        }

        CompiledMemoryMap bus = map.Build();
        CpuZ80 cpu = new(bus, new Ports(cassette));
        cassette.WideCharactersChanged = wide => video.WideCharacters = wide;
        IDevice[] devices = !expansionInterface
            ? [keyboard, video, cassette]
            : disk.Printer is { } printer
                ? [keyboard, video, cassette, disk, printer, new InterruptLine(cpu, disk)]
                : [keyboard, video, cassette, disk, new InterruptLine(cpu, disk)];
        Machine machine = new(cpu, bus, devices, new MachineTiming(ClockHz), continueWhenHalted: true);
        machine.Reset();
        return new Trs80Machine(machine, cpu, keyboard, video, cassette, disk, ramKb, expansionInterface);
    }

    /// <summary>The RESET button raises NMI: the ROM restarts and RAM, with a BASIC program, survives.</summary>
    public void PressResetButton() => _cpu.RaiseNmi();

    /// <summary>Side-effect free read for debuggers: reading the disk registers would acknowledge interrupts and data.</summary>
    public byte Peek(ushort address) =>
        address is >= Trs80ExpansionInterface.BaseAddress and < Trs80ExpansionInterface.BaseAddress + Trs80ExpansionInterface.Length
            ? Trs80ExpansionInterface.Peek((uint)(address - Trs80ExpansionInterface.BaseAddress))
            : Machine.Bus.Read(address);

    private sealed class MirroredKeyboard(Trs80Keyboard keyboard) : IMemoryMapped
    {
        public string Name => keyboard.Name;

        public byte Read(uint offset) => keyboard.Read(offset & 0xFF);

        public void Write(uint offset, byte value)
        {
        }

        // The keyboard itself is in the device list; the wrapper only decodes the address.
        public void Reset()
        {
        }

        public void Advance(long cycles)
        {
        }
    }

    private sealed class InterruptLine(CpuZ80 cpu, Trs80ExpansionInterface disk) : IDevice
    {
        public string Name => "TRS-80 INT line";

        public void Reset() => cpu.SetIrq(false);

        public void Advance(long cycles) => cpu.SetIrq(disk.InterruptRequest);
    }

    // The Model I decodes only A0-A7 for port $FF.
    private sealed class Ports(Trs80CassettePort cassette) : IPortBus
    {
        public byte In(ushort port) => (byte)port == 0xFF ? cassette.Read() : (byte)0xFF;

        public void Out(ushort port, byte value)
        {
            if ((byte)port == 0xFF)
            {
                cassette.Write(value);
            }
        }
    }
}
