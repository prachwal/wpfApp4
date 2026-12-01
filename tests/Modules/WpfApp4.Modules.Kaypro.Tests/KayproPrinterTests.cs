using System.IO;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Modules.Kaypro.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Kaypro.Tests;

public sealed class KayproPrinterTests
{
    private static void Print(KayproParallelPrinter printer, params byte[] data)
    {
        foreach (byte value in data)
        {
            printer.WriteData(value);
            printer.SetStrobe(true);
            printer.SetStrobe(false);
        }
    }

    [Fact]
    public void WithoutAFileOrCaptureThePrinterIsBusyAndTakesNothing()
    {
        var printer = new KayproParallelPrinter();

        Print(printer, 0x41);

        Assert.True(printer.Busy);
        Assert.Equal(0, printer.CapturedBytes);
    }

    [Fact]
    public void CapturingMakesItReadyAndKeepsEachStrobedByteOnce()
    {
        var printer = new KayproParallelPrinter { Capturing = true };

        Assert.False(printer.Busy);
        printer.WriteData(0x41);
        printer.SetStrobe(true);
        printer.SetStrobe(true); // the line stays high: one byte, not two
        printer.SetStrobe(false);
        Print(printer, 0x42, 0x43);

        Assert.Equal(new byte[] { 0x41, 0x42, 0x43 }, printer.CapturedData());
        Assert.Equal(3, printer.CapturedBytes);
    }

    [Fact]
    public void ACaptureBeyondTheLimitIsCutAndReported()
    {
        var printer = new KayproParallelPrinter { Capturing = true, CaptureLimit = 4 };

        Print(printer, 1, 2, 3, 4, 5, 6);

        Assert.Equal(4, printer.CapturedBytes);
        Assert.True(printer.CaptureOverflowed);
    }

    [Fact]
    public void ClearCaptureStartsANewSheet()
    {
        var printer = new KayproParallelPrinter { Capturing = true, CaptureLimit = 2 };
        Print(printer, 1, 2, 3);

        printer.ClearCapture();

        Assert.Equal(0, printer.CapturedBytes);
        Assert.False(printer.CaptureOverflowed);
        Assert.Empty(printer.CapturedData());
    }

    [Fact]
    public void ACapturingPrinterStillWritesTheFileWhenOneIsSet()
    {
        string file = Path.Combine(Path.GetTempPath(), $"kaypro-printer-{Guid.NewGuid():N}.prn");
        try
        {
            var printer = new KayproParallelPrinter { Capturing = true };
            printer.SetOutputPath(file);

            Print(printer, 0x48, 0x49);

            Assert.Equal(new byte[] { 0x48, 0x49 }, File.ReadAllBytes(file));
            Assert.Equal(2, printer.CapturedBytes);
        }
        finally { File.Delete(file); }
    }

    /// <summary>
    /// The 81-149C ROM's LIST routines (at $05EA and $05F2 in RAM): ready is bit 3 of system port 1Ch, a byte goes to port 08h, and
    /// the strobe is a pulse of bit 4 of 1Ch. Bit 5 is the drive motor (active low) and bit 6 the bell, so the pulse must touch neither.
    /// </summary>
    [Fact]
    public void ABiosStyleSequenceOnTheBusReachesTheCapture()
    {
        using var session = new KayproEmulatorSession();
        session.EnsureInitialized();
        KayproBus bus = session.BusForTests;

        Assert.NotEqual(0, bus.In(0x1C) & 0x08); // ready: a session always has paper
        bus.Out(0x08, (byte)'K');
        byte port = bus.In(0x1C);
        bus.Out(0x1C, (byte)(port | 0x10));
        bus.Out(0x1C, (byte)(port & ~0x10));

        Assert.Equal(new byte[] { (byte)'K' }, session.PrinterDeviceForTests.CapturedData());
    }

    [Fact]
    public void TheStrobePulseLeavesTheDriveMotorAndTheBellAlone()
    {
        using var session = new KayproEmulatorSession();
        session.EnsureInitialized();
        KayproBus bus = session.BusForTests;
        bus.Out(0x1C, 0x84); // bank: ROM, bit 5 low: motor on, bell (bit 6) off
        Assert.True(bus.Fdc.MotorOn);

        bus.Out(0x1C, 0x94); // strobe high
        Assert.True(bus.Fdc.MotorOn);
        Assert.Equal(0, bus.In(0x1C) & 0x40);
        bus.Out(0x1C, 0x84);

        bus.Out(0x1C, 0xA4); // bit 5 high: motor off
        Assert.False(bus.Fdc.MotorOn);
        bus.Out(0x1C, 0xC4); // bit 6 high: the bell reads back as set, whatever the printer says
        Assert.NotEqual(0, bus.In(0x1C) & 0x40);
    }

    [Fact]
    public void TheSessionRendersWhatWasPrintedAsPngPages()
    {
        using var session = new KayproEmulatorSession();
        session.EnsureInitialized();
        Print(session.PrinterDeviceForTests, [.. "HELLO KAYPRO\r\n"u8]);
        string directory = Path.Combine(Path.GetTempPath(), $"kaypro-printout-{Guid.NewGuid():N}");
        try
        {
            PrinterStatus status = Assert.IsType<PrinterStatus>(session.PrinterStatus);
            Assert.Equal("fx80", status.ProfileId);
            Assert.Null(status.DeviceNumber);
            Assert.Equal(14, status.BytesReceived);

            IReadOnlyList<string> files = session.SavePrintout(Path.Combine(directory, "job.png"));

            string page = Assert.Single(files);
            Assert.Equal("job-0001.png", Path.GetFileName(page));
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, File.ReadAllBytes(page)[..4]);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void ClearPrintoutAndAnEmptyJobWriteNothing()
    {
        using var session = new KayproEmulatorSession();
        session.EnsureInitialized();
        Print(session.PrinterDeviceForTests, 0x41);

        session.ClearPrintout();

        Assert.Equal(0, session.PrinterStatus?.BytesReceived);
        Assert.Empty(session.SavePrintout(Path.Combine(Path.GetTempPath(), "kaypro-never-written.png")));
    }
}
