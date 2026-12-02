namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class PrinterProfileTests
{
    [Fact]
    public void IdsAreUniqueAndLookedUpIgnoringCase()
    {
        Assert.Equal(PrinterProfiles.All.Count, PrinterProfiles.All.Select(profile => profile.Id).Distinct().Count());
        Assert.Same(PrinterProfiles.All[0], PrinterProfiles.Find(PrinterProfiles.All[0].Id.ToUpperInvariant()));
        Assert.Null(PrinterProfiles.Find("laserjet"));
        Assert.Null(PrinterProfiles.Find(null));
    }

    [Theory]
    [InlineData("mps801", 4)]
    [InlineData("mps803", 4)]
    [InlineData("nl10", 4)]
    [InlineData("fx80", 4)]
    [InlineData("fx100", 4)]
    [InlineData("1520", 6)]
    public void EveryProfileHasItsDeviceNumber(string id, int device) =>
        Assert.Equal(device, PrinterProfiles.Find(id)!.DeviceNumber);

    [Fact]
    public void EveryProfileCreatesAPrinterThatPrintsAJob()
    {
        foreach (var profile in PrinterProfiles.All)
        {
            var printer = profile.Create();
            Assert.Equal(profile.DeviceNumber, printer.PrimaryAddress);
            printer.OpenForHostWrite(profile.Kind == PrinterKind.Commodore1520 ? (byte)1 : (byte)0, openCommand: false);
            foreach (byte value in profile.Kind == PrinterKind.Commodore1520 ? "D40,-40\r"u8 : "HELLO\r"u8) printer.Write(value);
            printer.CloseChannel();

            using var result = printer.Render(dpi: 72, profile.Paper);

            Assert.True(result.Pages.Count >= 1, profile.Id);
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.IsError && diagnostic.Code is not ("MPS_GLYPH_MISSING"));
        }
    }

    [Fact]
    public void ProfilesAreAvailableByTransport()
    {
        Assert.Equal(["mps801", "mps803", "nl10", "fx80", "fx100", "1520"], PrinterProfiles.For(PrinterTransport.Iec).Select(p => p.Id));
        Assert.Equal(["fx80", "fx100"], PrinterProfiles.For(PrinterTransport.Centronics).Select(p => p.Id));
        Assert.Equal(["mps801", "mps803"], PrinterProfiles.For(PrinterTransport.Ieee488).Select(p => p.Id));
        Assert.Equal(["fx80"], PrinterProfiles.For(PrinterTransport.Sio).Select(p => p.Id));
    }
}
