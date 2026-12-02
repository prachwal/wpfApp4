namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class PrintInputFilterTests
{
    [Fact]
    public void IdentityFilterPreservesBytesAcrossChunks()
    {
        var filter = new IdentityFilter();

        Assert.Equal(new byte[] { 0x41 }, filter.Process([0x41]));
        Assert.Equal(new byte[] { 0x0D, 0x0A }, filter.Process([0x0D, 0x0A]));
    }

    [Fact]
    public void LineEndingFilterAddsLineFeedAndDoesNotDuplicateAcrossChunks()
    {
        var filter = new LineEndingFilter();

        Assert.Equal(new byte[] { 0x41, 0x0D, 0x0A }, filter.Process([0x41, 0x0D]));
        Assert.Equal(new byte[] { 0x42, 0x0D, 0x0A }, filter.Process([0x0A, 0x42, 0x0D]));
        Assert.Equal(new byte[] { 0x0D, 0x0A }, filter.Process([0x0D]));
    }

    [Fact]
    public void AtasciiFilterMapsEndOfLineAndPrinterControls()
    {
        var filter = new AtasciiFilter();

        Assert.Equal(new byte[] { (byte)'A', 0x0D, 0x0A, 0x0C, 0x08, 0x09, (byte)'?' },
            filter.Process([(byte)'A', 0x9B, 0x7D, 0x7E, 0x7F, 0x60]));
    }
}
