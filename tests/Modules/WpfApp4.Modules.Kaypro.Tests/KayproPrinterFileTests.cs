using System.IO;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Modules.Kaypro.Services;
using Xunit;

namespace WpfApp4.Modules.Kaypro.Tests;

public sealed class KayproPrinterFileTests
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

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"kaypro-printer-file-{Guid.NewGuid():N}.txt");

    [Fact]
    public void PrintedBytesAreAppendedToTheChosenFileAndTheOldTextIsKept()
    {
        string file = TempFile();
        try
        {
            File.WriteAllText(file, "old\n");
            using var session = new KayproEmulatorSession();
            session.EnsureInitialized();

            session.SetPrinterOutputFile(file);
            Assert.Equal(Path.GetFullPath(file), session.PrinterOutputFile);
            Print(session.PrinterDeviceForTests, [.. "HI"u8]);

            Assert.Equal("old\nHI", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void DetachingStopsTheFileWithoutTouchingWhatWasWritten()
    {
        string file = TempFile();
        try
        {
            using var session = new KayproEmulatorSession();
            session.EnsureInitialized();
            session.SetPrinterOutputFile(file);
            Print(session.PrinterDeviceForTests, [.. "A"u8]);

            session.SetPrinterOutputFile(null);
            Print(session.PrinterDeviceForTests, [.. "B"u8]);

            Assert.Null(session.PrinterOutputFile);
            Assert.Equal("A", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TheFileStaysAttachedWhenTheMachineIsBuiltAgain()
    {
        string file = TempFile();
        try
        {
            using var session = new KayproEmulatorSession();
            session.SetPrinterOutputFile(file);

            session.Reconfigure(KayproEmulatorSession.AvailableProfiles[0]);
            session.EnsureInitialized();
            Print(session.PrinterDeviceForTests, [.. "R"u8]);

            Assert.Equal("R", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void AFileThatCannotBeOpenedIsRefusedAndNothingChanges()
    {
        using var session = new KayproEmulatorSession();
        session.EnsureInitialized();

        // A folder cannot be opened as a file for writing.
        Exception? error = Record.Exception(() => session.SetPrinterOutputFile(Path.GetTempPath()));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name);
        Assert.Null(session.PrinterOutputFile);
    }
}
