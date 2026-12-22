using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Karta EGA z opcjonalnym option ROM-em (T12.02). Źródło: wpf-app src/.../Pc/EgaAdapter.cs, PcBus.cs (C0000h, porty),
/// PcMachine.cs:144-157 (nagłówek 55 AA, długość z bajtu 2 × 512 B), PcSwitches.cs:8 (SW1 bity 4-5 = 00 z ROM-em).
/// Prawdziwego ROM-u EGA nie ma w repo ani lokalnie (roms/ibm-pc-5150 ma tylko GLaBIOS, E:\emulators ma font 8x14),
/// więc testy używają syntetycznego nagłówka; testy z oryginalnym ROM-em powinny pomijać się bez pliku.
/// </summary>
public sealed class EgaAdapterTests
{
    private static readonly MachineProfile XtProfile = new(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);

    private static byte[] Bios()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        return bios;
    }

    private static byte[] OptionRom(byte blocks512 = 1)
    {
        var rom = new byte[blocks512 * 512];
        rom[0] = 0x55;
        rom[1] = 0xAA;
        rom[2] = blocks512;
        return rom;
    }

    private static (PcBus Bus, EgaAdapter Ega) BuildEga(ReadOnlyMemory<byte>? rom = null)
    {
        var built = PcMachine.Create(XtProfile, Bios(), new PcHardware(DriveB: false, EgaAdapter: true), rom ?? default);
        var bus = (PcBus)built.Machine.Bus;
        return (bus, bus.Ega ?? throw new InvalidOperationException("Brak EGA."));
    }

    [Fact]
    public void WithoutEgaCard_NoEgaPortsOrApertureExist()
    {
        var bus = (PcBus)PcMachine.Create(XtProfile, Bios(), new PcHardware(DriveB: false)).Machine.Bus;

        bus.Ega.Should().BeNull();
        bus.In(0x3C4).Should().Be(0xFF);
    }

    [Fact]
    public void Ega_SequencerRegistersAreReachableThroughPorts()
    {
        var (bus, _) = BuildEga();

        bus.Out(0x3C4, 2);
        bus.Out(0x3C5, 0x05);
        bus.In(0x3C4).Should().Be(2);
        bus.In(0x3C5).Should().Be(0x05);
    }

    [Fact]
    public void Ega_MonochromeCrtcPortsFollowMiscellaneousOutput()
    {
        var (bus, _) = BuildEga();
        bus.Out(0x3C2, 0xA2); // 0Fh: monochrome display
        bus.Out(0x3B4, 0x0D);
        bus.Out(0x3B5, 0x42);
        bus.In(0x3B5).Should().Be(0x42);
        bus.In(0x3D5).Should().Be(0xFF);
        bus.Out(0x3D5, 0x11); // inactive color ports
        bus.In(0x3B5).Should().Be(0x42);
        bus.Out(0x3C2, 0xA7);
        bus.In(0x3B5).Should().Be(0xFF);
        bus.In(0x3D5).Should().Be(0x42);
    }

    [Fact]
    public void AtBus_RoutesMonochromeEgaPorts()
    {
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var bus = (AtBus)PcAtMachine.Create(profile, hardware: new PcAtHardware(CmosDirectory: AtTestSupport.TempCmosDirectory())).Machine.Bus;
        bus.Out(0x3C2, 0xA2);
        bus.Out(0x3B4, 0x0D);
        bus.Out(0x3B5, 0x42);
        bus.In(0x3B5).Should().Be(0x42);
        bus.In(0x3D5).Should().Be(0xFF);
    }

    [Fact]
    public void Ega_TextAperture_StoresCharacterInPlane0AndAttributeInPlane1()
    {
        var (bus, ega) = BuildEga();

        bus.Write(0xB8000, (byte)'A');
        bus.Write(0xB8001, 0x07);

        bus.Read(0xB8000).Should().Be((byte)'A');
        ega.TextCells[0].Should().Be((byte)'A');
        ega.Attributes[0].Should().Be(0x07);
        bus.Read(0xB8000 + 0x2000).Should().Be(0x00); // wnętrze mapy 32 KiB (plan 0, adres tekstu 2000h), nie wygaszone
    }

    [Fact]
    public void Ega_PlanarWriteGoesOnlyToSelectedPlaneAndReadMapSelectsIt()
    {
        var (bus, _) = BuildEga();

        bus.Out(0x3CE, 6); bus.Out(0x3CF, 0x01); // grafika, okno A0000h (128 KiB)
        bus.Out(0x3CE, 5); bus.Out(0x3CF, 0x00); // odczyt sekwencyjny
        bus.Out(0x3C4, 4); bus.Out(0x3C5, 0x06); // zapis sekwencyjny
        bus.Out(0x3CE, 8); bus.Out(0x3CF, 0xFF); // maska bitów: wszystkie
        bus.Out(0x3C4, 2); bus.Out(0x3C5, 0x01); // mapa zapisu: tylko plan 0
        bus.Write(0xA0000, 0x80);

        bus.Read(0xA0000).Should().Be(0x80); // mapa odczytu 0
        bus.Out(0x3CE, 4); bus.Out(0x3CF, 1);
        bus.Read(0xA0000).Should().Be(0x00); // plan 1 nietknięty
    }

    [Fact]
    public void Ega_ConfigurationSwitchIsZeroWhenOptionRomPresent()
    {
        // SW1 bity 4-5 = 00: EGA z własnym ROM-em (wpf-app PcSwitches.cs:8).
        (PcSwitches.Sw1(new PcHardware(EgaAdapter: true), egaOptionRom: true) & 0x30).Should().Be(0x00);
        (PcSwitches.Sw1(new PcHardware(EgaAdapter: true), egaOptionRom: false) & 0x30).Should().Be(0x20);
    }

    [Fact]
    public void OptionRom_MapsReadOnlyAtC0000()
    {
        var (bus, _) = BuildEga(OptionRom());

        bus.Read(PcBus.EgaBiosStart).Should().Be(0x55);
        bus.Read(PcBus.EgaBiosStart + 1).Should().Be(0xAA);
        bus.Write(PcBus.EgaBiosStart, 0x00);
        bus.Read(PcBus.EgaBiosStart).Should().Be(0x55); // tylko do odczytu
        bus.Read(PcBus.EgaBiosStart + 0x200).Should().Be(0xFF); // dopełnienie do 32 KiB
    }

    [Fact]
    public void OptionRom_WithoutHeaderSignature_IsRejected()
    {
        var rom = OptionRom();
        rom[0] = 0x00;

        var act = () => PcMachine.Create(XtProfile, Bios(), new PcHardware(EgaAdapter: true), rom);

        act.Should().Throw<ProfileException>().WithMessage("*55 AA*");
    }

    [Fact]
    public void OptionRom_WithoutEgaCard_IsRejected()
    {
        var act = () => PcMachine.Create(XtProfile, Bios(), new PcHardware(DriveB: false), OptionRom());

        act.Should().Throw<ProfileException>().WithMessage("*karty EGA*");
    }
}
