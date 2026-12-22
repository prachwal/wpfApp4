using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Z80Pio;
using WpfApp4.Emu.Devices.Z80Sio;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Factory and built-in boot ROM builder for Kaypro II / 4 (Z80 CP/M) machines.
/// </summary>
public static class KayproMachine
{
    public const string ProfileName = "kaypro2";
    public const int RomSize = 0x0800;
    public const int Kaypro4RomSize = 0x1000;

    public static readonly DiskGeometry DiskGeometry = new(40, 1, 10, 512, FirstSector: 0);
    public static readonly DiskGeometry Kaypro4DiskGeometry = new(80, 2, 10, 512, FirstSector: 0);

    private const int FloppyDataRateBitsPerSecond = 250_000;

    public static BuiltMachine Create(MachineConfiguration configuration, IDiskImage? diskImage = null, ReadOnlyMemory<byte>? bootRom = null)
    {
        if (!new ConfigurationValidator(KayproConfigurations.Catalog).Validate(configuration).IsValid)
            throw new ArgumentException("Invalid Kaypro configuration.", nameof(configuration));

        var profile = new MachineProfile(configuration.Id, "z80", (int)configuration.NumberParameter(MachineConfiguration.ClockParameter)!.Value,
            Memory: [], Devices: [], Ports: [], DisplayName: configuration.Name);
        return Create(profile, diskImage, bootRom, configuration.BoardKey == "kaypro-4");
    }

    public static BuiltMachine Create(
        KayproProfile profile,
        IDiskImage? diskImage = null,
        ReadOnlyMemory<byte>? bootRom = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        MachineProfile runtimeProfile = new(
            profile.Id,
            "z80",
            profile.ClockHz,
            Memory: [],
            Devices: [],
            Ports: [],
            DisplayName: profile.DisplayName);

        return Create(runtimeProfile, diskImage, bootRom, profile.Kaypro4Model);
    }

    public static BuiltMachine Create(
        MachineProfile profile,
        IDiskImage? diskImage = null,
        ReadOnlyMemory<byte>? bootRom = null,
        bool kaypro4Model = false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!string.Equals(profile.Cpu, "z80", StringComparison.OrdinalIgnoreCase))
        {
            throw new ProfileException($"Profile '{profile.Name}' for Kaypro requires a Z80 CPU.");
        }

        int romSize = kaypro4Model ? Kaypro4RomSize : RomSize;
        byte[] rom = bootRom?.ToArray() ?? CreateBootRom(romSize);
        if (rom.Length != romSize)
        {
            throw new ArgumentException($"Kaypro boot ROM must be {romSize} bytes.", nameof(bootRom));
        }

        KayproVideo video = new();
        Z80Sio sio = new();
        Z80Pio pioGeneral = new();
        Z80Pio pioSystem = new();
        KayproSioEndpoint serial = new(sio);
        KayproParallelPrinter printer = new();
        KayproBell bell = new(profile.CpuClockHz);
        sio.TransmitB += bell.Transmit;

        Wd1793 fdc = new(
            byteCycles: GetFloppyByteCycles(profile.CpuClockHz),
            cpuClockHz: profile.CpuClockHz,
            doubleDensity: true);

        FloppyFormat[] supportedFormats = kaypro4Model
            ? [FloppyFormats.Kaypro4Dsdd, FloppyFormats.KayproIISsdd]
            : [FloppyFormats.KayproIISsdd];
        FloppyFormat defaultFormat = kaypro4Model ? FloppyFormats.Kaypro4Dsdd : FloppyFormats.KayproIISsdd;

        FloppyDrive[] drives =
        [
            new(fdc, 0, "A", supportedFormats) { DriveStandard = kaypro4Model ? "5.25\" DS/DD 800 KB" : "5.25\" SS/DD 200 KB" },
            new(fdc, 1, "B", supportedFormats) { DriveStandard = kaypro4Model ? "5.25\" DS/DD 800 KB" : "5.25\" SS/DD 200 KB" }
        ];
        if (diskImage is not null)
        {
            drives[0].Attach(diskImage, null, defaultFormat);
        }

        KayproKeyboard keyboard = new(sio);
        KayproBus bus = new(rom, video, keyboard, serial, printer, sio, pioGeneral, pioSystem, fdc, bell);
        CpuZ80 cpu = new(bus, bus);
        bus.AttachCpu(cpu);

        Machine machine = new(cpu, bus, [bus], new MachineTiming(profile.CpuClockHz), continueWhenHalted: true);
        Dictionary<string, IDevice> devices = new(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["video"] = video,
            ["keyboard"] = keyboard,
            ["rs232"] = serial,
            ["printer"] = printer,
            ["bell"] = bell,
            ["sio"] = sio,
            ["pio-general"] = pioGeneral,
            ["pio-system"] = pioSystem,
            ["fdc"] = fdc,
            ["floppy"] = new FloppyDriveSet(drives)
        };

        return new BuiltMachine(machine, devices);
    }

    public static byte[] CreateBootRom(int size = RomSize)
    {
        List<byte> payload = [0x3E, 0x00, 0xD3, 0x1C, 0x3E, 0x80, 0xD3, 0x1C];
        ReadOnlySpan<byte> banner = "KAYPRO II"u8;
        for (int index = 0; index < banner.Length; index++)
        {
            uint address = KayproBus.VideoStart + (uint)index;
            payload.AddRange([0x3E, banner[index], 0x32, (byte)address, (byte)(address >> 8)]);
        }

        payload.Add(0x76);
        byte[] payloadBytes = [.. payload];

        byte[] rom = new byte[size];
        Array.Fill(rom, (byte)0xFF);
        byte[] loader = [0x21, 0x20, 0x00, 0x11, 0x00, (byte)(size >> 8), 0x01, (byte)payloadBytes.Length, 0x00, 0xED, 0xB0, 0xC3, 0x00, (byte)(size >> 8)];
        loader.CopyTo(rom, 0);
        payloadBytes.CopyTo(rom, 0x20);
        return rom;
    }

    public static byte[] CreateSectorReadRom()
    {
        byte[] rom = new byte[RomSize];
        Array.Fill(rom, (byte)0xFF);
        byte[] program = [0x3E, 0x00, 0xD3, 0x12, 0x3E, 0x00, 0xD3, 0x11, 0x3E, 0x80, 0xD3, 0x10, 0x76, 0x18, 0xFE];
        program.CopyTo(rom, 0);
        byte[] nmiHandler = [0xDB, 0x13, 0x47, 0x3E, 0xD0, 0xD3, 0x10, 0x78, 0x32, 0x00, 0x30, 0xED, 0x45];
        nmiHandler.CopyTo(rom, 0x66);
        return rom;
    }

    private static int GetFloppyByteCycles(long cpuClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        long wholeBytes = cpuClockHz / FloppyDataRateBitsPerSecond;
        long remainingBits = cpuClockHz % FloppyDataRateBitsPerSecond;
        long cycles = (wholeBytes * 8) + (((remainingBits * 8) + FloppyDataRateBitsPerSecond - 1) / FloppyDataRateBitsPerSecond);
        if (cycles > int.MaxValue)
        {
            throw new ProfileException($"Kaypro profile '{ProfileName}' CPU clock is too high for floppy timing.");
        }

        return (int)Math.Max(1, cycles);
    }
}
