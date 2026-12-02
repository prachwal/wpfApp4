using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Karta Hercules (T12.01). Źródło zachowania: wpf-app test/Emulation/WpfApp.Emu.Tests/Machines/MdaHerculesAdapterTests.cs
/// oraz wpf-app src/.../Pc/PcBus.cs (porty 3B8h/3BFh, status 3BAh bit 7). Port 3BFh bit 0 włącza bank 2 (grafika),
/// 3B8h bit 1 wybiera grafikę; bez grafiki obraz z banku 1 nie jest widoczny.
/// </summary>
public sealed class HerculesAdapterTests
{
    private static readonly MachineProfile XtProfile = new(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);

    private static (PcBus Bus, PcVideo Video) Build(PcHardware hardware)
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var built = PcMachine.Create(XtProfile, bios, hardware);
        return ((PcBus)built.Machine.Bus, Assert.IsType<PcVideo>(built.Devices["video"]));
    }

    [Fact]
    public void Hercules_TextBankIsVisibleAndUpperBankIsGatedUntilGraphicsEnabled()
    {
        var (bus, _) = Build(new PcHardware(DriveB: false, HerculesAdapter: true));

        bus.Write(PcBus.MonochromeVideoStart, (byte)'H');
        bus.Read(PcBus.MonochromeVideoStart).Should().Be((byte)'H');
        bus.Read(PcBus.MonochromeVideoStart + PcVideo.MonochromeMemorySize).Should().Be(0xFF);
        (bus.In(0x3BA) & 0x80).Should().Be(0x80);
        bus.Read(PcBus.VideoStart).Should().Be(0xFF); // brak okna CGA
    }

    [Fact]
    public void Hercules_GraphicsSwitchesTo720x348AndInterleavesBanks()
    {
        var (bus, video) = Build(new PcHardware(DriveB: false, HerculesAdapter: true));

        bus.Out(0x3BF, 0x01); // zezwól na bank 2
        bus.Out(0x3B8, 0x0B); // grafika, obraz włączony, strona 0
        bus.Write(PcBus.MonochromeVideoStart, 0x80);                   // bank 0, linia 0, piksel x=0
        bus.Write(PcBus.MonochromeVideoStart + 0x2000, 0x40);          // bank 1, linia 1, piksel x=1
        bus.Write(PcBus.MonochromeVideoStart + 0x7FFF, 0x5A);

        video.IsGraphics.Should().BeTrue();
        ((IPcGraphicsDisplay)video).RasterWidth.Should().Be(720);
        ((IPcGraphicsDisplay)video).RasterHeight.Should().Be(348);
        var frame = new byte[720 * 348];
        video.CopyGraphicsFrameTo(frame);
        frame[0].Should().Be(1);
        frame[1].Should().Be(0);
        frame[720 + 1].Should().Be(1);
        bus.Read(PcBus.MonochromeVideoStart + 0x7FFF).Should().Be(0x5A);
        bus.In(0x3D8).Should().Be(0xFF); // porty CGA 3D0h-3DFh nieobecne
    }

    [Fact]
    public void Hercules_UpperBankIsReachableOnlyAfter3BF()
    {
        var (bus, _) = Build(new PcHardware(DriveB: false, HerculesAdapter: true));

        bus.Out(0x3BF, 0x01);
        bus.Write(PcBus.MonochromeVideoStart + 0x7FFF, 0x5A);
        bus.Read(PcBus.MonochromeVideoStart + 0x7FFF).Should().Be(0x5A);
    }

    [Fact]
    public void Mda_IgnoresHerculesGraphicsControl()
    {
        var (bus, video) = Build(new PcHardware(DriveB: false, MdaAdapter: true));

        bus.Out(0x3BF, 0x01);
        bus.Out(0x3B8, 0x0B);
        bus.Write(PcBus.MonochromeVideoStart, (byte)'M');

        video.IsGraphics.Should().BeFalse();
        bus.Read(PcBus.MonochromeVideoStart).Should().Be((byte)'M');
        bus.Read(PcBus.MonochromeVideoStart + PcVideo.MonochromeMemorySize).Should().Be(0xFF);
    }

    [Fact]
    public void Hercules_ReportsMonochromeInEquipmentSwitches()
    {
        // SW1 bity 4-5 = 11 (monochromatyczna), jak dla MDA; BIOS czyta je przy starcie.
        PcSwitches.Sw1(new PcHardware(HerculesAdapter: true)).Should().Be(PcSwitches.Sw1(new PcHardware(MdaAdapter: true)));
        (PcSwitches.Sw1(new PcHardware(HerculesAdapter: true)) & 0x30).Should().Be(0x30);
    }
}
