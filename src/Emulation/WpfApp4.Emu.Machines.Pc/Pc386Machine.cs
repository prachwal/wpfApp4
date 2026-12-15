using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Generic PC 386: an 80386DX (<see cref="Cpu80386"/>, 20 MHz) on the AT bus (<see cref="AtBus"/>: RAM above 1 MiB up to 64 MiB, A20 through the 8042 and
/// port 92h, BIOS 64 KiB mapped under 4 GiB). The 387 is off unless <see cref="Pc386Hardware.Coprocessor"/> asks for it. No PCI here; the NE2000 (<see cref="Pc386Hardware.Network"/>, backend net-none) is optional (T16 stage 4); the ATAPI CD-ROM (secondary IDE, <see cref="AtBus.CdController"/>) is fitted with <see cref="Pc386Hardware.CdRom"/>.
/// </summary>
// perf-reviewed 2026-12-04: Create runs once per power-on; the run loop is Machine + Cpu80386 + AtBus, none of which this class touches. Cpu80386 reaches the bus
// through FallbackWideBus (AtBus is not IWideBus). Measured (Release, Pc386MachineTests.Run_ShouldNotAllocate_AndReportSpeed, JMP $ loop, best of 5): 20 M cycles in 175 ms (~114 M cycles/s, 5.7x real time at 20 MHz), 40 B allocated in total; no before figure, the class is new.
public static class Pc386Machine
{
    public const string ProfileName = "generic-pc-386";
    public const long ClockHz = 20_000_000;

    /// <summary>Built-in test BIOS: HLT at F000:0000 and a far jump there from the reset vector.</summary>
    public static byte[] CreateTestBios() => PcAtMachine.CreateTestBios();

    /// <param name="bios">BIOS 64 KiB or 256 KiB; without it the built-in test (HLT at F000:0000) runs.</param>
    /// <param name="videoBios">Optional option ROM of the video card (55 AA) at C0000h; needs <see cref="Pc386Hardware.EgaAdapter"/>.</param>
    public static BuiltMachine Create(MachineProfile profile, ReadOnlyMemory<byte>? bios = null, Pc386Hardware? hardware = null, ReadOnlyMemory<byte>? videoBios = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var model = profile.Cpu.ToLowerInvariant() switch
        {
            "80386" => Cpu80386Model.I80386DX,
            "80486" or "80486dx" => Cpu80386Model.I80486DX,
            "80486sx" => Cpu80386Model.I80486SX,
            "80486dx2" => Cpu80386Model.I80486DX2,
            _ => throw new ProfileException($"Profile '{profile.Name}' needs an 80386 or 80486 CPU.")
        };
        if (profile.CpuClockHz <= 0)
            throw new ProfileException($"Profile '{profile.Name}' needs a positive CpuClockHz.");

        hardware ??= Pc386Hardware.Default;
        var biosBytes = bios?.ToArray() ?? CreateTestBios();
        var clockHz = profile.CpuClockHz;
        var bus = new AtBus(
            ramBytes: hardware.RamBytes, profile: profile.Name, cmosStorageDirectory: hardware.CmosDirectory, cpuClockHz: clockHz,
            bios: biosBytes, egaAdapter: hardware.EgaAdapter, egaBios: videoBios, adLib: hardware.AdLib, soundBlaster: hardware.SoundBlaster,
            com1: hardware.Com1, serialMouse: hardware.SerialMouse, ps2Mouse: hardware.Ps2Mouse, vgaAdapter: hardware.VgaAdapter,
            systemControlPortA: true, lpt1: hardware.Lpt1, cdRom: hardware.CdRom, ne2000: hardware.Network, soundBlasterJumpers: hardware.SoundBlasterJumpers,
            com1Jumpers: hardware.Com1Jumpers, lpt1Jumpers: hardware.Lpt1Jumpers,
            com2: hardware.Com2, com2Jumpers: hardware.Com2Jumpers, serialMouseOnCom2: hardware.SerialMouseOnCom2, virtMouse: hardware.VirtMouse,
            snapshotCpuModel: hardware.DriveB && hardware.DriveAType == 2 && hardware.DriveBType == 4 ? model : null); // port 92h (fast A20) is on every 386 chipset board
        bus.Cmos.SetFloppyDriveTypes(hardware.DriveAType, hardware.DriveB ? hardware.DriveBType : (byte)0);
        if (hardware.DriveB) bus.Fdc.SetEightyTrackDrive(1, hardware.DriveBType >= 2);
        bus.Fdc.SetEightyTrackDrive(0, hardware.DriveAType >= 2);
        bus.Cmos.SetFixedDiskType((byte)((hardware.HardDiskInstalled ? 0x20 : 0x00) | (hardware.SecondHardDisk ? 0x02 : 0x00)));
        // Boot order for the Bochs BIOS (CMOS 3Dh: 1 = floppy, 2 = hard disk): the disk first when there is one, else the floppy.
        bus.Cmos.SetBootOrder(hardware.HardDiskInstalled ? (byte)2 : (byte)1, hardware.HardDiskInstalled ? (byte)1 : (byte)2);
        var integratedFpu = model is Cpu80386Model.I80486DX or Cpu80386Model.I80486DX2;
        var hasCoprocessor = integratedFpu || hardware.Coprocessor;
        bus.Cmos.SetCoprocessorInstalled(hasCoprocessor);
        bus.Cmos.SetMemorySize(hardware.RamBytes);
        var cpu = new Cpu80386(bus, bus, model);
        bus.AttachCpu(cpu);
        if (hasCoprocessor)
        {
            var fpu = new Fpu80387(new Fpu8087State(), bus, cpu);
            bus.AttachCoprocessor(fpu);
            cpu.AttachCoprocessor(fpu);
        }

        // COM1 and its mouse are advanced by the bus itself (see PcAtMachine).
        // perf-reviewed 2026-12-07: scaled device batch ceiling 256 -> 512 (~7.75 us @ 66 MHz; I/O and VGA still flush immediately via BeforeDeviceAccess);
        // combined with V86/code-page optimizations: live FreeDOS + Jemm386 @ 66 MHz 20.3 FPS (34%) -> 28.1 FPS (47%).
        var batchCycles = (int)Math.Clamp(clockHz / 125_000L, 64L, 512L);
        var machine = new Machine(cpu, bus, [bus], new MachineTiming(clockHz), continueWhenHalted: true, deviceBatchCycles: batchCycles);
        bus.ResetRequested += cpu.Reset;

        IFloppyDrive[] drives = hardware.DriveB
            ? [new FloppyDrive(bus.Fdc, 0, "A", FloppyFormats.IbmPcAt) { DriveStandard = PcAtMachine.DriveStandard(hardware.DriveAType) },
               new FloppyDrive(bus.Fdc, 1, "B", FloppyFormats.IbmPcAt) { DriveStandard = PcAtMachine.DriveStandard(hardware.DriveBType) }]
            : [new FloppyDrive(bus.Fdc, 0, "A", FloppyFormats.IbmPcAt) { DriveStandard = PcAtMachine.DriveStandard(hardware.DriveAType) }];
        var devices = new Dictionary<string, IDevice>(StringComparer.Ordinal)
        {
            ["bus"] = bus,
            ["console"] = bus.KeyboardInput,
            ["keyboard"] = bus.KeyboardController,
            ["pic"] = bus.InterruptController,
            ["dma"] = bus.Dma,
            ["cmos"] = bus.Cmos,
            ["floppy"] = new FloppyDriveSet(drives),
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
        Uart8250? hostSerial = bus.SerialMouse is null
            ? bus.Com1 ?? bus.Com2
            : hardware.SerialMouseOnCom2 ? bus.Com1 : bus.Com2;
        if (hostSerial is not null) devices["serial-line"] = hostSerial;
        if (bus.SerialMouse is not null) devices["serial-mouse"] = bus.SerialMouse;
        if (bus.Lpt1 is not null) devices["lpt1"] = bus.Lpt1;
        if (bus.Ne2000 is not null) devices["network"] = bus.Ne2000;
        if (bus.VirtMouse is not null) devices["virtmouse"] = bus.VirtMouse;
        return new BuiltMachine(machine, devices);
    }
}

/// <summary>Equipment of the Generic PC 386 board.</summary>
/// <param name="Coprocessor">80387 (CR0.ET, IRQ13, ports F0h/F1h, CMOS 14h bit 1); off by default, switched on in the configurator.</param>
/// <param name="CdRom">ATAPI CD-ROM drive on the secondary IDE channel (170h, IRQ 15); off by default, it costs nothing while off.</param>
/// <param name="Network">NE2000 network card (port, IRQ, MAC, backend); null = no card, which costs nothing. The backend is <c>net-none</c> so far (T16 stage 4).</param>
/// <param name="SoundBlasterJumpers">Port, IRQ and DMA of the Sound Blaster card; null = 220h, IRQ 7, DMA 1.</param>
/// <param name="DriveAType">CMOS 10h type of drive A (1 = 360 KB, 2 = 1.2 MB, 3 = 720 KB, 4 = 1.44 MB).</param>
public sealed record Pc386Hardware(int RamBytes = 16 * 1024 * 1024, bool EgaAdapter = true, bool VgaAdapter = false, bool DriveB = true,
    string? CmosDirectory = null, bool HardDiskInstalled = false, bool SecondHardDisk = false, bool Coprocessor = false,
    bool AdLib = false, bool SoundBlaster = false, bool Com1 = false, bool SerialMouse = false, bool Ps2Mouse = false, bool Lpt1 = false,
    byte DriveAType = 2, byte DriveBType = 4, bool CdRom = false, Ne2000Config? Network = null, SoundBlasterConfig? SoundBlasterJumpers = null,
    PcPortConfig? Com1Jumpers = null, PcPortConfig? Lpt1Jumpers = null,
    bool Com2 = false, PcPortConfig? Com2Jumpers = null, bool SerialMouseOnCom2 = false, bool VirtMouse = false)
{
    public static Pc386Hardware Default { get; } = new();
}
