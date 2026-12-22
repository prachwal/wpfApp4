using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Składa IBM PC/AT 5170 (80286 przy 6 lub 8 MHz) z magistralą <see cref="AtBus"/>.</summary>
public static class PcAtMachine
{
    public const string ProfileName = "ibm-pc-5170";
    public const long ClockHz = 6_000_000;

    /// <param name="bios">BIOS 64 KiB albo 256 KiB; bez niego działa wbudowany test (HLT pod FFFF0h).</param>
    /// <param name="hardware">Wyposażenie płyty; domyślnie 2 MiB RAM, EGA, stacja A i B.</param>
    /// <param name="egaBios">Opcjonalny option ROM EGA (sygnatura 55 AA) pod C0000h; wymaga EGA.</param>
    public static BuiltMachine Create(MachineProfile profile, ReadOnlyMemory<byte>? bios = null, PcAtHardware? hardware = null, ReadOnlyMemory<byte>? egaBios = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!string.Equals(profile.Cpu, "80286", StringComparison.OrdinalIgnoreCase))
            throw new ProfileException($"Profil '{profile.Name}' wymaga CPU 80286.");
        if (profile.CpuClockHz <= 0)
            throw new ProfileException($"Profil '{profile.Name}' wymaga dodatniego CpuClockHz.");

        hardware ??= PcAtHardware.Default;
        var biosBytes = bios?.ToArray() ?? CreateTestBios();
        var clockHz = profile.CpuClockHz;
        var bus = new AtBus(
            ramBytes: hardware.RamBytes, profile: profile.Name, cmosStorageDirectory: hardware.CmosDirectory, cpuClockHz: clockHz,
            bios: biosBytes, egaAdapter: hardware.EgaAdapter, egaBios: egaBios, adLib: hardware.AdLib, soundBlaster: hardware.SoundBlaster,
            com1: hardware.Com1, serialMouse: hardware.SerialMouse, ps2Mouse: hardware.Ps2Mouse, mdaAdapter: hardware.MdaAdapter,
            herculesAdapter: hardware.HerculesAdapter, vgaAdapter: hardware.VgaAdapter, systemControlPortA: hardware.SystemControlPortA, lpt1: hardware.Lpt1,
            ne2000: hardware.Network, soundBlasterJumpers: hardware.SoundBlasterJumpers, com1Jumpers: hardware.Com1Jumpers, lpt1Jumpers: hardware.Lpt1Jumpers,
            com2: hardware.Com2, com2Jumpers: hardware.Com2Jumpers, serialMouseOnCom2: hardware.SerialMouseOnCom2, virtMouse: hardware.VirtMouse,
            refreshStalls: hardware.ExactTiming, timedStorage: hardware.ExactTiming);
        // Typ z napędu A (360 KB / 1,2 MB / 720 KB / 1,44 MB); płyty PS/2 z planar-fdc-144 mają zawsze 1,44 MB.
        var planar144 = profile.Board?.Planar?.Contains("planar-fdc-144", StringComparer.Ordinal) == true;
        var floppyType = planar144 ? (byte)4 : hardware.DriveAType;
        var floppyTypeB = planar144 ? (byte)4 : hardware.DriveBType ?? floppyType;
        bus.Cmos.SetFloppyDriveTypes(floppyType, hardware.DriveB ? floppyTypeB : (byte)0);
        if (hardware.DriveB) bus.Fdc.SetEightyTrackDrive(1, floppyTypeB >= 2);
        bus.Fdc.SetEightyTrackDrive(0, floppyType >= 2); // 1,2 MB i 1,44 MB: napęd 80-ścieżkowy
        // CMOS 12h: wysoki nibble = typ dysku C:, niski = typ dysku D: (typ 2 = 615/4/17).
        bus.Cmos.SetFixedDiskType((byte)((hardware.HardDiskInstalled ? 0x20 : 0x00) | (hardware.SecondHardDisk ? 0x02 : 0x00)));
        bus.Cmos.SetCoprocessorInstalled(hardware.Coprocessor);
        bus.Cmos.SetMonochromeDisplay(hardware.MdaAdapter || hardware.HerculesAdapter);
        bus.Cmos.SetMemorySize(hardware.RamBytes);
        var cpu = new Cpu80286(bus, bus, hardware.ExactTiming, hardware.ExactTiming ? bus.HasSystemRamWaitState : null);
        bus.AttachCpu(cpu);
        if (hardware.Coprocessor)
        {
            var fpu = new Fpu80287(new Fpu8087State(), bus, cpu);
            bus.AttachCoprocessor(fpu);
            cpu.AttachCoprocessor(fpu);
        }

        // Dokładne taktowanie zostaje na pojedynczych krokach; szybka ścieżka grupuje takty urządzeń (synchronizacja w AtBus).
        var serialMouse = bus.SerialMouse;
        // The bus advances COM1 and the mouse itself (on the base clock); listing the mouse here too would tick it a second time on CPU cycles.
        var machine = new Machine(cpu, bus, [bus], new MachineTiming(clockHz), continueWhenHalted: true, deviceBatchCycles: hardware.ExactTiming ? 0 : 64,
            useBusStalls: hardware.ExactTiming);
        bus.ResetRequested += cpu.Reset;

        IFloppyDrive[] drives = hardware.DriveB
            ? [new FloppyDrive(bus.Fdc, 0, "A", FloppyFormats.IbmPcAt) { DriveStandard = DriveStandard(floppyType) },
               new FloppyDrive(bus.Fdc, 1, "B", FloppyFormats.IbmPcAt) { DriveStandard = DriveStandard(floppyTypeB) }]
            : [new FloppyDrive(bus.Fdc, 0, "A", FloppyFormats.IbmPcAt) { DriveStandard = DriveStandard(floppyType) }];
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["console"] = bus.KeyboardInput,
            ["keyboard"] = bus.KeyboardController,
            ["pic"] = bus.InterruptController,
            ["dma"] = bus.Dma,
            ["cmos"] = bus.Cmos,
            ["floppy"] = new FloppyDriveSet(drives),
            // Dyski C: i D: montuje sesja przez bus.HardDriveC / HardDriveD (jak bus.XtIde.Drive w XT).
            ["hdc"] = bus.HardDiskController,
            ["floppycontroller"] = bus.Fdc,
            ["pit"] = bus.Pit,
            ["ppi"] = bus.Ppi,
            ["video"] = bus.Ega is not null ? bus.Ega : bus.Video,
            ["post"] = bus.Post,
            ["speaker"] = new PcSpeaker(bus.Pit, bus.Ppi),
        };
        if (bus.AdLib is not null) devices["adlib"] = bus.AdLib;
        if (bus.SoundBlaster is not null) devices["sb"] = bus.SoundBlaster;
        if (bus.Com1 is not null) devices["com1"] = bus.Com1;
        if (bus.Com2 is not null) devices["com2"] = bus.Com2;
        Uart8250? hostSerial = serialMouse is null
            ? bus.Com1 ?? bus.Com2
            : hardware.SerialMouseOnCom2 ? bus.Com1 : bus.Com2;
        if (hostSerial is not null) devices["serial-line"] = hostSerial;
        if (serialMouse is not null) devices["serial-mouse"] = serialMouse;
        if (bus.Lpt1 is not null) devices["lpt1"] = bus.Lpt1;
        if (bus.Ne2000 is not null) devices["network"] = bus.Ne2000;
        if (bus.VirtMouse is not null) devices["virtmouse"] = bus.VirtMouse;
        return new BuiltMachine(machine, devices);
    }

    /// <summary>Opis standardu napędu z typu CMOS 10h (1 = 360 KB, 2 = 1,2 MB, 3 = 720 KB, 4 = 1,44 MB).</summary>
    internal static string? DriveStandard(byte cmosType) => cmosType switch
    {
        1 => "5,25″ · 360 KB",
        2 => "5,25″ · 1,2 MB",
        3 => "3,5″ · 720 KB",
        4 => "3,5″ · 1,44 MB",
        _ => null
    };

    public static byte[] CreateTestBios()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xFF);
        bios[0] = 0xF4; // HLT
        bios[1] = 0xEB; bios[2] = 0xFD; // wait for an interrupt
        byte[] resetVector = [0xEA, 0x00, 0x00, 0x00, 0xF0];
        resetVector.CopyTo(bios, 0xFFF0);
        return bios;
    }
}

/// <summary>Wyposażenie płyty AT.</summary>
/// <param name="CmosDirectory">Katalog zapisu CMOS (pliki z czasem i ustawieniami); null = bez zapisu.</param>
/// <param name="Coprocessor">Koprocesor 80287 (IRQ13, porty F0h/F1h, bit 1 bajtu wyposażenia CMOS 14h).</param>
/// <param name="Ps2Mouse">Mysz PS/2 na porcie pomocniczym 8042 (IRQ12).</param>
/// <param name="AdLib">Karta AdLib (OPL2 pod 388h/389h).</param>
/// <param name="SoundBlaster">Sound Blaster 2.0 (220h, IRQ 7, DMA 1); zawiera AdLib.</param>
/// <param name="SoundBlasterJumpers">Port, IRQ i DMA karty Sound Blaster (zworki); null = 220h, IRQ 7, DMA 1.</param>
/// <param name="Com1">Karta szeregowa COM1 (3F8h, IRQ 4).</param>
/// <param name="SerialMouse">Mysz Microsoft na COM1 (wymaga <see cref="Com1"/>).</param>
/// <param name="SecondHardDisk">Drugi dysk (D:) na kontrolerze WD1003: bity 0–3 CMOS 12h.</param>
/// <param name="DriveAType">Wpis typu stacji A w CMOS 10h (1 = 360 KB, 2 = 1,2 MB, 3 = 720 KB, 4 = 1,44 MB).</param>
/// <param name="VgaAdapter">Karta VGA zamiast EGA (wymaga <see cref="EgaAdapter"/>).</param>
/// <param name="Lpt1">Port równoległy LPT1 (378h, IRQ 7) bez urządzenia; drukarka, Covox, port gier i magnetofon nie mają tu jeszcze pól.</param>
/// <param name="SystemControlPortA">Port systemowy 92h płyt PS/2 (bit 1 = A20, bit 0 = szybki reset); wyłączony: port nie odpowiada, jak w 5170.</param>
public sealed record PcAtHardware(int RamBytes = 2 * 1024 * 1024, bool ExactTiming = false, bool EgaAdapter = true, bool DriveB = true,
    bool HardDiskInstalled = false, string? CmosDirectory = null, bool Coprocessor = false, byte DriveAType = 2, byte? DriveBType = null,
    bool SecondHardDisk = false, bool AdLib = false, bool SoundBlaster = false, bool Com1 = false, bool SerialMouse = false,
    bool Ps2Mouse = false, bool MdaAdapter = false, bool HerculesAdapter = false, bool VgaAdapter = false, bool SystemControlPortA = false, bool Lpt1 = false,
    SoundBlasterConfig? SoundBlasterJumpers = null, PcPortConfig? Com1Jumpers = null, PcPortConfig? Lpt1Jumpers = null, Ne2000Config? Network = null,
    bool Com2 = false, PcPortConfig? Com2Jumpers = null, bool SerialMouseOnCom2 = false, bool VirtMouse = false)
{
    public static PcAtHardware Default { get; } = new();
}
