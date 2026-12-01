using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Modules.Emulator.Services;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class RrNetSessionTests
{
    [Fact]
    public void AttachAndDetach_UseCartridgeSlotAndRefuseSnapshots()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetRrNetAttached(true));
        Assert.True(session.RrNetAttached);
        Assert.IsType<RrNetCartridge>(session.InstalledCartridge);
        Assert.Throws<InvalidOperationException>(() => session.CaptureSaveState());
        Assert.True(session.SetRrNetAttached(false));
        Assert.False(session.RrNetAttached);
        Assert.Null(session.InstalledCartridge);
    }

    [Fact]
    public void Reconfigure_PreservesCardAndRejectsConflictingSerialCartridge()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetRrNetAttached(true));
        string address = Assert.IsType<RrNetCartridge>(session.InstalledCartridge).MacAddress;
        session.Reconfigure(TvStandard.Ntsc, session.SidModel, session.DiskMode);
        Assert.True(session.RrNetAttached);
        Assert.Equal(address, Assert.IsType<RrNetCartridge>(session.InstalledCartridge).MacAddress);
        Assert.Throws<InvalidOperationException>(() => session.Reconfigure(
            TvStandard.Pal, session.SidModel, session.DiskMode, serialInterface: C64SerialInterface.SwiftLinkDe));
        Assert.Equal(TvStandard.Ntsc, session.Region);
        Assert.True(session.RrNetAttached);
    }
}
