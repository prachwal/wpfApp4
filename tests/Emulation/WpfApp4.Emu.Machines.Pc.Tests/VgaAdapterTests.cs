using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Karta VGA bez ROM-ów (T14.21): DAC 3C6h–3C9h, tryb 13h (chain-4, 256 kolorów przez DAC), tryb 12h (planarnie, 640x480) i wybór karty w magistrali.
/// Źródło: wpf-app VgaAdapter.cs (dziedziczy po EgaAdapter, rejestry i pamięć planarna wspólne).
/// </summary>
public sealed class VgaAdapterTests
{
    private static readonly MachineProfile XtProfile = new(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);

    private static byte[] Bios()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        return bios;
    }

    private static void Seq(VgaAdapter vga, byte index, byte value) { vga.Out(0x3C4, index); vga.Out(0x3C5, value); }

    private static void Gc(VgaAdapter vga, byte index, byte value) { vga.Out(0x3CE, index); vga.Out(0x3CF, value); }

    private static void Crtc(VgaAdapter vga, byte index, byte value) { vga.Out(0x3D4, index); vga.Out(0x3D5, value); }

    /// <summary>Rejestr atrybutów: adres i dane na jednym porcie (przerzutnik zaczyna od adresu). Bit 5 adresu (PAS) włącza obraz.</summary>
    private static void Attr(VgaAdapter vga, byte index, byte value) { vga.Out(0x3C0, (byte)(index | 0x20)); vga.Out(0x3C0, value); }

    /// <summary>Tryb 13h jak po INT 10h: chain-4, 256 kolorów (AC 10h bit 6), 320x200 (400 linii z podwójnym skanowaniem), 80 bajtów na wiersz.</summary>
    private static VgaAdapter Mode13h()
    {
        var vga = new VgaAdapter();
        Seq(vga, 2, 0x0F);
        Seq(vga, 4, 0x0E);
        Gc(vga, 5, 0x40);
        Gc(vga, 6, 0x05);
        Attr(vga, 0x10, 0x41);
        Crtc(vga, 0x01, 0x4F);
        Crtc(vga, 0x07, 0x02);
        Crtc(vga, 0x12, 0x8F);
        Crtc(vga, 0x09, 0x80);
        Crtc(vga, 0x13, 0x28);
        return vga;
    }

    /// <summary>Tryb 12h: planarnie, 640x480, 80 bajtów na wiersz.</summary>
    private static VgaAdapter Mode12h()
    {
        var vga = new VgaAdapter();
        Seq(vga, 2, 0x0F);
        Seq(vga, 4, 0x06);   // bez odd/even i chain-4 (po resecie włączony odd/even jak w EGA)
        Gc(vga, 6, 0x05);
        Crtc(vga, 0x01, 0x4F);
        Crtc(vga, 0x07, 0x02);
        Crtc(vga, 0x12, 0xDF);
        Crtc(vga, 0x13, 0x28);
        return vga;
    }

    private static byte[] Render(VgaAdapter vga)
    {
        var indices = new byte[vga.GraphicsWidth * vga.GraphicsHeight];
        vga.CopyGraphicsFrameTo(indices);
        return indices;
    }

    [Fact]
    public void Dac_ResetPaletteAndWritesExpandTo8Bits()
    {
        var vga = new VgaAdapter();
        Span<uint> argb = new uint[256];
        vga.CopyDacPaletteTo(argb);
        argb[0].Should().Be(0xFF000000u);
        argb[6].Should().Be(0xFFAA5500u, "kolor 6 po resecie to brąz (2Ah, 15h, 00h)");

        vga.Out(0x3C8, 5);
        vga.Out(0x3C9, 63);
        vga.Out(0x3C9, 0);
        vga.Out(0x3C9, 32);
        vga.CopyDacPaletteTo(argb);
        argb[5].Should().Be(0xFFFF0082u, "63 -> 255, 0 -> 0, 32 -> 130 (v·4 + v/16)");
    }

    [Fact]
    public void Dac_ReadBackReturnsTheWrittenComponentsAndAutoIncrements()
    {
        var vga = new VgaAdapter();
        vga.Out(0x3C8, 9);
        vga.Out(0x3C9, 1);
        vga.Out(0x3C9, 2);
        vga.Out(0x3C9, 3);

        vga.Out(0x3C7, 9);
        vga.In(0x3C7).Should().Be(3, "tryb odczytu DAC");
        vga.In(0x3C9).Should().Be(1);
        vga.In(0x3C9).Should().Be(2);
        vga.In(0x3C9).Should().Be(3);
        vga.In(0x3C8).Should().Be(10, "indeks zapisu po trzech składowych przeszedł o jeden wpis");
    }

    [Fact]
    public void Chain4_PixelsFollowTheirAddressLowBitsAndUseTheDac()
    {
        var vga = Mode13h();
        vga.GraphicsWidth.Should().Be(320);
        vga.GraphicsHeight.Should().Be(200);

        vga.WriteMemory(0xA0000, 1);        // x=0, y=0: płaszczyzna 0
        vga.WriteMemory(0xA0001, 2);        // x=1, y=0: płaszczyzna 1
        vga.WriteMemory(0xA0000 + 320, 7);  // x=0, y=1: adres 80 w płaszczyźnie 0

        var pixels = Render(vga);
        pixels[0].Should().Be(1);
        pixels[1].Should().Be(2);
        pixels[320].Should().Be(7);

        vga.Out(0x3C8, 7);
        vga.Out(0x3C9, 63);
        vga.Out(0x3C9, 0);
        vga.Out(0x3C9, 0);
        Span<uint> argb = new uint[256];
        vga.CopyDacPaletteTo(argb);
        argb[pixels[320]].Should().Be(0xFFFF0000u, "indeks obrazu jest wpisem DAC");
    }

    [Fact]
    public void PelMask_LimitsTheDacIndexOfTheImage()
    {
        var vga = Mode13h();
        vga.WriteMemory(0xA0000, 0x17);
        vga.Out(0x3C6, 0x0F);

        Render(vga)[0].Should().Be(0x07);
    }

    [Fact]
    public void Mode12h_IsPlanar640x480WithSixteenColours()
    {
        var vga = Mode12h();
        vga.GraphicsWidth.Should().Be(640);
        vga.GraphicsHeight.Should().Be(480);

        vga.WriteMemory(0xA0000, 0x80);   // bit 7 we wszystkich czterech płaszczyznach = kolor 15 w pikselu 0

        var pixels = Render(vga);
        pixels[0].Should().Be(15);
        pixels[1].Should().Be(0);
    }

    [Fact]
    public void XtBus_WithVgaCard_InstallsTheVgaAdapterInTheEgaSlot()
    {
        var rom = new byte[0x8000];   // option ROM VGA: 55 AA, długość w blokach 512 B
        rom[0] = 0x55;
        rom[1] = 0xAA;
        rom[2] = 64;
        var built = PcMachine.Create(XtProfile, Bios(), new PcHardware(DriveB: false, EgaAdapter: true, VgaAdapter: true), rom);
        var bus = (PcBus)built.Machine.Bus;

        bus.Ega.Should().BeOfType<VgaAdapter>();
        bus.Out(0x3C6, 0x3F);
        bus.In(0x3C6).Should().Be(0x3F, "DAC 3C6h jest podpięty pod magistralę XT");
    }

    [Fact]
    public void XtBus_VgaWithoutEga_IsRefused()
    {
        Action act = () => PcMachine.Create(XtProfile, Bios(), new PcHardware(DriveB: false, VgaAdapter: true));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AtBus_WithVgaCard_InstallsTheVgaAdapter()
    {
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, hardware: new PcAtHardware(VgaAdapter: true, CmosDirectory: AtTestSupport.TempCmosDirectory()));

        built.Devices["video"].Should().BeOfType<VgaAdapter>();
    }
}
