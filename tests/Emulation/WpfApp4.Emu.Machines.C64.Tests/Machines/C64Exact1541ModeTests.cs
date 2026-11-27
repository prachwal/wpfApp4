using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64Exact1541ModeTests
{
    [Fact]
    public void LegacyFactory_UsesHleByDefaultAndCanOptIntoExactDrive()
    {
        var hle = C64Machine.Create(C64Machine.CreateTestRoms());
        Assert.False(((CbmIecBus)hle.Devices["iec"]).IsLineLevelMode);
        Assert.DoesNotContain("drive1541", hle.Devices.Keys);

        var exact = C64Machine.Create(C64Machine.CreateTestRoms(), diskMode: DiskEmulationMode.Exact1541, driveRom: CreateDriveRom());
        Assert.True(((CbmIecBus)exact.Devices["iec"]).IsLineLevelMode);
        Assert.IsType<Cbm1541DriveMachine>(exact.Devices["drive1541"]);
    }

    [Fact]
    public void CycleFactory_UsesHleByDefaultAndCanOptIntoExactDrive()
    {
        var hle = C64CycleMachine.Create(C64Machine.CreateTestRoms());
        Assert.False(((CbmIecBus)hle.Devices["iec"]).IsLineLevelMode);
        Assert.DoesNotContain("drive1541", hle.Devices.Keys);

        var exact = C64CycleMachine.Create(C64Machine.CreateTestRoms(), DiskEmulationMode.Exact1541, CreateDriveRom());
        Assert.True(((CbmIecBus)exact.Devices["iec"]).IsLineLevelMode);
        Assert.IsType<Cbm1541DriveMachine>(exact.Devices["drive1541"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactMode_AdvancesDriveAtOneMegahertzRelativeToHostCycles(bool cycleMachine)
    {
        var roms = C64Machine.CreateTestRoms();
        var built = cycleMachine
            ? C64CycleMachine.Create(roms, DiskEmulationMode.Exact1541, CreateDriveRom())
            : C64Machine.Create(roms, diskMode: DiskEmulationMode.Exact1541, driveRom: CreateDriveRom());
        var drive = (Cbm1541DriveMachine)built.Devices["drive1541"];

        built.Machine.Run(2_000, CancellationToken.None);

        var expectedCycles = built.Machine.TotalCpuCycles * Cbm1541DriveMachine.DriveClockHz / built.Machine.Timing.CpuClockHz;
        Assert.Equal(expectedCycles, drive.TotalDriveCycles);
    }

    [Fact]
    public void ExactMode_RequiresDriveRom()
    {
        Assert.Throws<ArgumentException>(() => C64Machine.Create(C64Machine.CreateTestRoms(), diskMode: DiskEmulationMode.Exact1541));
        Assert.Throws<ArgumentException>(() => C64CycleMachine.Create(C64Machine.CreateTestRoms(), DiskEmulationMode.Exact1541));
    }

    private static byte[] CreateDriveRom()
    {
        var rom = new byte[Cbm1541DriveMachine.RomSize];
        Array.Fill(rom, (byte)0xEA);
        rom[0] = 0x4C;
        rom[1] = 0x00;
        rom[2] = 0xC0;
        rom[0x3FFC] = 0x00;
        rom[0x3FFD] = 0xC0;
        return rom;
    }
}
