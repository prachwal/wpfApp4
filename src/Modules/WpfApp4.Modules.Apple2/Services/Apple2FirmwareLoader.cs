using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2.Services;

internal sealed record Apple2FirmwareImage(byte[] MainRom, byte[]? ProgrammerAidRom, string MainDescription,
    string ExtensionDescription, string? Error);

internal static class Apple2FirmwareLoader
{
    public static bool TryReadMainRom(string path, out byte[] rom) => TryRead(path, Apple2Machine.RomLength, out rom);

    public static bool TryReadExtensionRom(string path, out byte[] rom) => TryRead(path, Apple2Bus.ProgrammerAidRomLength, out rom);

    public static bool TryReadSuperSerialRom(string path, out byte[] rom) => TryRead(path, Apple2SuperSerialCard.RomLength, out rom);

    public static bool TryReadSilentypeRom(string path, out byte[] rom) => TryRead(path, Apple2SilentypeCard.RomLength, out rom);

    public static bool TryReadParallelPrinterRom(string path, out byte[] rom) => TryRead(path, Apple2ParallelPrinterCard.RomLength, out rom);

    public static bool TryReadMemoryExpansionRom(string path, out byte[] rom) =>
        TryRead(path, Apple2MemoryExpansionCard.RomLength, out rom) || TryRead(path, 2 * 1024, out rom);

    public static bool TryReadClockRom(string path, out byte[] rom) =>
        TryRead(path, Apple2ClockCard.RomLength, out rom) || TryRead(path, 2 * 1024, out rom);

    public static bool TryReadEightyColumnRom(string path, out byte[] rom) =>
        TryRead(path, Apple2EightyColumnCard.RomLength, out rom);

    public static bool TryReadGrapplerPlusRom(string path, out byte[] rom) =>
        TryRead(path, Apple2GrapplerPlusCard.RomLength4K, out rom) || TryRead(path, Apple2GrapplerPlusCard.RomLength2K, out rom);

    public static bool TryReadMouseRom(string path, out byte[] rom) =>
        TryRead(path, Apple2MouseCard.RomLength, out rom);

    public static bool TryReadPage(string path, out byte[] page) => TryRead(path, 2 * 1024, out page);

    public static Apple2FirmwareImage Load(MachineFirmwareSetting settings, byte[] defaultRom)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(defaultRom);
        if (defaultRom.Length != Apple2Machine.RomLength) throw new ArgumentException("The fallback ROM must be 8 KiB.", nameof(defaultRom));

        byte[] mainRom = defaultRom;
        string mainDescription = "Local ROM";
        string? error = null;
        string?[] pages = [settings.Page0Path, settings.Page1Path, settings.Page2Path, settings.Page3Path];
        bool hasPages = pages.Any(path => !string.IsNullOrWhiteSpace(path));
        bool allPages = pages.All(path => !string.IsNullOrWhiteSpace(path));

        if (settings.UseDiagnosticFirmware)
        {
            mainRom = Apple2DiagnosticRom.Create();
            mainDescription = "Diagnostic firmware";
        }
        else if (allPages)
        {
            byte[] assembled = new byte[Apple2Machine.RomLength];
            for (int index = 0; index < pages.Length; index++)
            {
                if (!TryReadPage(pages[index]!, out byte[] page))
                {
                    error = $"ROM page {index + 1} is missing or is not 2 KiB.";
                    mainRom = Apple2DiagnosticRom.Create();
                    mainDescription = "Diagnostic firmware fallback";
                    break;
                }

                page.CopyTo(assembled, index * page.Length);
            }

            if (error is null)
            {
                mainRom = assembled;
                mainDescription = "Imported pages E000–F800";
            }
        }
        else if (hasPages && string.IsNullOrWhiteSpace(settings.MainRomPath))
        {
            mainRom = Apple2DiagnosticRom.Create();
            mainDescription = "Diagnostic firmware fallback";
        }
        else if (!string.IsNullOrWhiteSpace(settings.MainRomPath))
        {
            if (TryReadMainRom(settings.MainRomPath, out byte[] loaded))
            {
                mainRom = loaded;
                mainDescription = Path.GetFileName(settings.MainRomPath);
            }
            else
            {
                mainRom = Apple2DiagnosticRom.Create();
                mainDescription = "Diagnostic firmware fallback";
                error = "The selected main ROM is missing or is not 8 KiB.";
            }
        }
        else
        {
            mainDescription = defaultRom.AsSpan().SequenceEqual(Apple2DiagnosticRom.Create())
                ? "Diagnostic firmware"
                : "Local ROM";
        }

        byte[]? programmerAidRom = null;
        string extensionDescription = "Disabled";
        if (!string.IsNullOrWhiteSpace(settings.ExtensionRomPath))
        {
            if (TryReadExtensionRom(settings.ExtensionRomPath, out byte[] extension))
            {
                programmerAidRom = extension;
                extensionDescription = Path.GetFileName(settings.ExtensionRomPath);
            }
            else
            {
                error = "The selected Programmer's Aid ROM is missing or is not 2 KiB.";
            }
        }

        return new(mainRom, programmerAidRom, mainDescription, extensionDescription, error);
    }

    private static bool TryRead(string path, int expectedLength, out byte[] data)
    {
        data = [];
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            byte[] loaded = File.ReadAllBytes(path);
            if (loaded.Length != expectedLength) return false;
            data = loaded;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
