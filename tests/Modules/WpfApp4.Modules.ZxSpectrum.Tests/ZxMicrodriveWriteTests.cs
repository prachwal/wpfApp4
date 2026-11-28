using System.IO;
using WpfApp4.Emu.Machines.ZxSpectrum;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>Writing to a Microdrive (Fuse peripherals/if1.c, port_mdr_out).</summary>
public sealed class ZxMicrodriveWriteTests(ITestOutputHelper output)
{
    private const ushort StatusPort = 0x00EF;
    private const ushort DataPort = 0x00E7;
    private const int Sector = ZxMdrCartridge.SectorLength;

    private static ZxBus CreateBus(ZxMdrCartridge cartridge)
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById("zx48")!;
        ZxUla ula = new(model.FrameTStates);
        ZxBus bus = new(model, new ZxMemory(model, new byte[16_384]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        ZxInterface1 interface1 = new(new byte[ZxInterface1.RomLength]);
        interface1.Insert(0, cartridge);
        bus.Interface1 = interface1;
        for (int drive = 8; drive >= 1; drive--) // select drive 1
        {
            byte data = (byte)(drive == 1 ? 0 : 1);
            bus.Out(StatusPort, (byte)(0xEE | data));
            bus.Out(StatusPort, (byte)(0xEC | data));
        }

        return bus;
    }

    private static void WriteBlock(ZxBus bus, ReadOnlySpan<byte> payload, bool goodPreamble = true)
    {
        _ = bus.In(StatusPort); // aligns the head to the next block
        for (int i = 0; i < 10; i++) bus.Out(DataPort, 0x00);
        bus.Out(DataPort, 0xFF);
        bus.Out(DataPort, goodPreamble ? (byte)0xFF : (byte)0x55);
        foreach (byte value in payload) bus.Out(DataPort, value);
    }

    private static bool SeesSync(ZxBus bus)
    {
        bool sync = false;
        for (int i = 0; i < 40; i++) sync |= (bus.In(StatusPort) & 0x02) == 0;
        return sync;
    }

    [Fact]
    public void BlankCartridge_IsUnformatted_AndHasNoSync()
    {
        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank(10);

        Assert.Equal(10, blank.SectorCount);
        Assert.False(blank.IsWriteProtected);
        Assert.False(blank.IsModified);
        Assert.All(blank.Data, b => Assert.Equal(0xFF, b));
        Assert.False(SeesSync(CreateBus(blank)));
    }

    [Fact]
    public void Write_StoresTheBytesAfterThePreamble_AndFormatsTheBlock()
    {
        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank(10);
        ZxBus bus = CreateBus(blank);
        byte[] header = [.. Enumerable.Range(1, 15).Select(i => (byte)i)];

        WriteBlock(bus, header);

        Assert.Equal(header, blank.Data[..15]);
        Assert.Equal(0xFF, blank.Data[15]);
        Assert.True(blank.IsModified);
    }

    [Fact]
    public void Write_AlternatesHeaderAndRecordBlocks_AndNeverRunsPastABlock()
    {
        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank(10);
        ZxBus bus = CreateBus(blank);

        WriteBlock(bus, [.. Enumerable.Repeat((byte)0x11, 40)]);  // header takes 15 only
        WriteBlock(bus, [.. Enumerable.Repeat((byte)0x22, 600)]); // record takes 528 only
        WriteBlock(bus, [.. Enumerable.Repeat((byte)0x33, 15)]);  // next sector header

        Assert.All(blank.Data[..15], b => Assert.Equal(0x11, b));
        Assert.All(blank.Data[15..Sector], b => Assert.Equal(0x22, b));
        Assert.All(blank.Data[Sector..(Sector + 15)], b => Assert.Equal(0x33, b));
        Assert.Equal(0xFF, blank.Data[Sector + 15]);
    }

    [Fact]
    public void Write_OfEveryBlock_FormatsTheWholeLoop()
    {
        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank(10);
        ZxBus bus = CreateBus(blank);
        for (int sector = 0; sector < 10; sector++)
        {
            WriteBlock(bus, new byte[15]);
            WriteBlock(bus, new byte[528]);
        }

        Assert.All(blank.Data, b => Assert.Equal(0, b));
        Assert.True(SeesSync(bus));
    }

    [Fact]
    public void Write_WithoutAValidPreamble_LeavesTheBlockUnformatted()
    {
        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank(10);
        ZxBus bus = CreateBus(blank);
        for (int sector = 0; sector < 20; sector++) WriteBlock(bus, new byte[15], goodPreamble: false);

        Assert.False(SeesSync(bus));
    }

    [Fact]
    public void ProtectedCartridge_ReportsItAndNeverChanges()
    {
        byte[] image = new byte[(10 * Sector) + 1];
        Array.Fill(image, (byte)0x5A);
        image[^1] = 1;
        ZxMdrCartridge cartridge = ZxMdrCartridge.Parse(image);
        ZxBus bus = CreateBus(cartridge);

        Assert.Equal(0, bus.In(StatusPort) & 0x01);
        WriteBlock(bus, new byte[15]);
        WriteBlock(bus, new byte[528]);

        Assert.False(cartridge.IsModified);
        Assert.Equal(image, cartridge.ToImage());
        Assert.True(SeesSync(bus));
    }

    [Fact]
    public void Image_RoundTripsDataAndProtection()
    {
        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank(10);
        Assert.Equal((10 * Sector) + 1, blank.ToImage().Length);
        Assert.Equal(0, blank.ToImage()[^1]);

        blank.IsWriteProtected = true;

        Assert.True(blank.IsModified);
        Assert.True(ZxMdrCartridge.Parse(blank.ToImage()).IsWriteProtected);
    }

    // ---------- the original ROM ----------

    private static byte[]? Rom(string name)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "roms", "zxspectrum", name);
            if (File.Exists(candidate)) return File.ReadAllBytes(candidate);
        }

        return null;
    }

    /// <summary>
    /// Types a 128 BASIC line. The first key goes alone because the editor redraws on it after a report,
    /// then waits until typing has finished and the Microdrive motor has stopped.
    /// </summary>
    private string Command(ZxInterface1Tests.Spectrum spectrum, ZxInterface1 interface1, string line)
    {
        spectrum.Bus.Keyboard.TypeAscii(line[..1]);
        spectrum.RunFrames(120);
        spectrum.Bus.Keyboard.TypeAscii(line[1..] + "\r");
        for (int i = 0; i < 100 && spectrum.Bus.Keyboard.IsTyping; i++) spectrum.RunFrames(20);
        spectrum.RunFrames(100);
        for (int i = 0; i < 300 && interface1.RunningDrives.Any(); i++) spectrum.RunFrames(50);
        spectrum.RunFrames(100);
        string screen = spectrum.ReadScreen();
        output.WriteLine($"> {line}\n{string.Join('\n', screen.Split('\n').Where(l => l.Trim().Length > 0))}");
        Assert.False(interface1.RunningDrives.Any(), $"The motor is still running after: {line}");
        return screen;
    }

    private static (ZxInterface1Tests.Spectrum, ZxInterface1) Boot128(byte[] mainRom, byte[] shadowRom, ZxMdrCartridge cartridge)
    {
        ZxInterface1Tests.Spectrum spectrum = new(mainRom, "zx128", fontOffset: 0x7D00);
        ZxInterface1 interface1 = new(shadowRom);
        interface1.Insert(0, cartridge);
        spectrum.Bus.Interface1 = interface1;
        spectrum.Reset();
        spectrum.RunFrames(250);
        spectrum.Chord("CAPS", "6"); // menu: cursor down to "128 BASIC"
        spectrum.Chord("ENTER");
        spectrum.RunFrames(150);
        return (spectrum, interface1);
    }

    [Theory]
    [InlineData("if1-2.rom")]
    [InlineData("if1-1.rom")]
    public void RealRom_FormatSaveCatAndLoad_SurviveSavingTheImage(string interfaceRom)
    {
        byte[]? mainRom = Rom("zx-spectrum128.rom");
        byte[]? shadowRom = Rom(interfaceRom);
        if (mainRom is null || shadowRom is null)
        {
            output.WriteLine($"Skipped: roms/zxspectrum/zx-spectrum128.rom and {interfaceRom} are required.");
            return;
        }

        ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank();
        (ZxInterface1Tests.Spectrum spectrum, ZxInterface1 interface1) = Boot128(mainRom, shadowRom, blank);

        Assert.Contains("0 OK", Command(spectrum, interface1, "format \"m\";1;\"newcart\""), StringComparison.Ordinal);
        Assert.True(blank.IsModified);
        string empty = Command(spectrum, interface1, "cat 1");
        Assert.Contains("newcart", empty, StringComparison.Ordinal);

        _ = Command(spectrum, interface1, "10 rem written by the emulator");
        Assert.Contains("0 OK", Command(spectrum, interface1, "save *\"m\";1;\"prog\""), StringComparison.Ordinal);
        Assert.Contains("prog", Command(spectrum, interface1, "cat 1"), StringComparison.Ordinal);

        // A second machine with the image as it would be written to disk.
        byte[] image = blank.ToImage();
        (ZxInterface1Tests.Spectrum other, ZxInterface1 otherInterface) = Boot128(mainRom, shadowRom, ZxMdrCartridge.Parse(image));
        Assert.Contains("prog", Command(other, otherInterface, "cat 1"), StringComparison.Ordinal);
        Assert.Contains("0 OK", Command(other, otherInterface, "load *\"m\";1;\"prog\""), StringComparison.Ordinal);
        Assert.Contains("written by the emulator", Command(other, otherInterface, "list"), StringComparison.Ordinal);

        // Erasing removes the file again.
        Assert.Contains("0 OK", Command(other, otherInterface, "erase \"m\";1;\"prog\""), StringComparison.Ordinal);
        Assert.DoesNotContain("prog", Command(other, otherInterface, "cat 1"), StringComparison.Ordinal);
    }

    [Fact]
    public void RealRom_SaveToAProtectedCartridge_FailsAndLeavesItUnchanged()
    {
        byte[]? mainRom = Rom("zx-spectrum128.rom");
        byte[]? shadowRom = Rom("if1-2.rom");
        if (mainRom is null || shadowRom is null)
        {
            output.WriteLine("Skipped: roms/zxspectrum/zx-spectrum128.rom and if1-2.rom are required.");
            return;
        }

        ZxMdrCartridge cartridge = ZxMdrCartridge.CreateBlank();
        (ZxInterface1Tests.Spectrum spectrum, ZxInterface1 interface1) = Boot128(mainRom, shadowRom, cartridge);
        _ = Command(spectrum, interface1, "format \"m\";1;\"locked\"");
        cartridge.IsWriteProtected = true;
        byte[] before = cartridge.ToImage();
        _ = Command(spectrum, interface1, "10 rem nope");

        string report = Command(spectrum, interface1, "save *\"m\";1;\"prog\"");

        Assert.DoesNotContain("0 OK", report, StringComparison.Ordinal);
        Assert.Contains("Drive 'write' protected", report, StringComparison.Ordinal);
        Assert.Equal(before, cartridge.ToImage());
    }
}
