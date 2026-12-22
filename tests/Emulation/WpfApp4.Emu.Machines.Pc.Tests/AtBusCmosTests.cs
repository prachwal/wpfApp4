using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Rejestry CMOS widziane przez magistralę AT (wycięte z testów CMOS, bo dotyczą płyty AT).</summary>
public sealed class AtBusCmosTests
{
    [Fact]
    public void AtBus_ShouldExposeCmosAndNmiMask()
    {
        var bus = new AtBus();
        bus.Out(0x70, 0x8D);
        Assert.True(bus.NmiMasked);
        Assert.Equal(0x80, bus.In(0x71));
    }

    [Fact]
    public void AtProfile_ShouldReportTwo1200KbFloppyDrives()
    {
        var bus = new AtBus();
        bus.Out(0x70, 0x10);
        Assert.Equal(0x22, bus.In(0x71));
    }

    [Fact]
    public void AtProfile_ShouldReportType2HardDisk()
    {
        var bus = new AtBus();
        bus.Out(0x70, 0x12);
        Assert.Equal(0x20, bus.In(0x71));
        bus.Out(0x70, 0x19);
        Assert.Equal(0, bus.In(0x71));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void PcAtMachine_ShouldReportConfiguredMemoryToSetup(int megabytes)
    {
        var built = PcAtMachine.Create(new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []),
            new byte[0x10000], hardware: new PcAtHardware(RamBytes: megabytes * 1024 * 1024));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        int ReadWord(byte lowRegister)
        {
            bus.Out(0x70, lowRegister);
            int low = bus.In(0x71);
            bus.Out(0x70, (byte)(lowRegister + 1));
            return low | bus.In(0x71) << 8;
        }

        Assert.Equal(640, ReadWord(0x15));
        Assert.Equal((megabytes - 1) * 1024, ReadWord(0x17));
        Assert.Equal((megabytes - 1) * 1024, ReadWord(0x30));
    }

    /// <summary>Maszyna składana bez dysku C: CMOS 12h = 0 (BIOS nie czeka na dysk), suma kontrolna 2Eh-2Fh zgodna z 10h-2Dh.</summary>
    [Fact]
    public void PcAtMachine_WithoutHardDisk_ClearsType12AndKeepsChecksum()
    {
        var dir = AtTestSupport.TempCmosDirectory();
        var built = PcAtMachine.Create(new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []),
            new byte[0x10000], hardware: new PcAtHardware(CmosDirectory: dir));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        bus.Out(0x70, 0x12);
        Assert.Equal(0x00, bus.In(0x71));
        int sum = 0;
        for (byte register = 0x10; register <= 0x2D; register++)
        {
            bus.Out(0x70, register);
            sum += bus.In(0x71);
        }
        bus.Out(0x70, 0x2E);
        int stored = bus.In(0x71) << 8;
        bus.Out(0x70, 0x2F);
        stored |= bus.In(0x71);
        Assert.Equal(sum & 0xFFFF, stored);
    }
}
