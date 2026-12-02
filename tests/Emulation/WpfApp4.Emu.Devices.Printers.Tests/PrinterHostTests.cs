namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class PrinterHostTests
{
    [Fact]
    public void SelectsProfilesAndInvokesMachineAttachmentWithoutKnowingItsBus()
    {
        PrinterProfile? attachedProfile = null;
        PrintCapture? attachedCapture = null;
        var host = new PrinterHost(PrinterTransport.Centronics, (profile, capture) =>
        {
            attachedProfile = profile;
            attachedCapture = capture;
        });

        Assert.True(host.SetPrinter("fx100"));
        Assert.Equal("fx100", attachedProfile?.Id);
        Assert.Same(host.Capture, attachedCapture);
        Assert.False(host.SetPrinter("mps801"));
        Assert.True(host.SetPrinter(null));
        Assert.Null(attachedProfile);
        Assert.Null(host.Capture);
    }

    [Fact]
    public void ExposesStatusRawDataAndFilteredPages()
    {
        using var host = new PrinterHost(PrinterTransport.Centronics, static (_, _) => { },
            inputFilterFactory: static () => new LineEndingFilter());
        Assert.True(host.SetPrinter("fx80"));
        host.Capture!.Add("HELLO\r"u8);

        Assert.Equal(6, host.Status!.BytesReceived);
        Assert.Equal("HELLO\r"u8.ToArray(), host.RawPrintout());
        Assert.NotEmpty(host.RenderPrintout());
        host.Clear();
        Assert.Equal(0, host.Status!.BytesReceived);
    }

    [Fact]
    public void ReportsDataChangesFromTheAttachedCapture()
    {
        using var host = new PrinterHost(PrinterTransport.Centronics, static (_, _) => { });
        int changes = 0;
        host.Changed += () => changes++;
        host.SetPrinter("fx80");
        host.Capture!.Add((byte)'A');

        Assert.Equal(2, changes);
    }
}
