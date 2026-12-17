using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Machines.Apple2e;

namespace WpfApp4.Modules.Apple2e.Services;

internal sealed record Apple2eFirmwareImage(byte[] MainRom, byte[]? VideoRom, string MainDescription, string VideoDescription, string? Error);

internal static class Apple2eFirmwareLoader
{
    public const int VideoRomLength = 4 * 1024;

    public static bool TryReadMainRom(string path, out byte[] rom) => TryRead(path, Apple2eBus.RomLength, out rom);
    public static bool TryReadVideoRom(string path, out byte[] rom) => TryRead(path, VideoRomLength, out rom);
    public static bool TryReadSuperSerialRom(string path, out byte[] rom) => TryRead(path, Apple2SuperSerialCard.RomLength, out rom);
    public static bool TryReadSilentypeRom(string path, out byte[] rom) => TryRead(path, Apple2SilentypeCard.RomLength, out rom);
    public static bool TryReadParallelPrinterRom(string path, out byte[] rom) => TryRead(path, Apple2ParallelPrinterCard.RomLength, out rom);
    public static bool TryReadMemoryExpansionRom(string path, out byte[] rom) =>
        TryRead(path, Apple2MemoryExpansionCard.RomLength, out rom) || TryRead(path, 2 * 1024, out rom);
    public static bool TryReadClockRom(string path, out byte[] rom) =>
        TryRead(path, Apple2ClockCard.RomLength, out rom) || TryRead(path, 2 * 1024, out rom);
    public static bool TryReadGrapplerPlusRom(string path, out byte[] rom) =>
        TryRead(path, Apple2GrapplerPlusCard.RomLength4K, out rom) || TryRead(path, Apple2GrapplerPlusCard.RomLength2K, out rom);
    public static bool TryReadMouseRom(string path, out byte[] rom) => TryRead(path, Apple2MouseCard.RomLength, out rom);
    public static bool TryReadDisk2Prom(string path, out byte[] rom) => TryRead(path, Apple2Disk2Card.PromSize, out rom);

    public static Apple2eFirmwareImage Load(MachineFirmwareSetting settings, byte[] defaultRom, byte[]? defaultVideoRom)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(defaultRom);
        if (defaultRom.Length != Apple2eBus.RomLength)
            throw new ArgumentException("The fallback Apple IIe ROM must be 16 KiB.", nameof(defaultRom));

        byte[] mainRom = defaultRom;
        string mainDescription = "Enhanced Apple IIe ROM (16 KiB)";
        string? error = null;

        if (!string.IsNullOrWhiteSpace(settings.MainRomPath))
        {
            if (TryReadMainRom(settings.MainRomPath, out byte[] loaded))
            {
                mainRom = loaded;
                mainDescription = Path.GetFileName(settings.MainRomPath);
            }
            else
            {
                error = "The selected Apple IIe main ROM is missing or is not 16 KiB.";
            }
        }

        byte[]? videoRom = defaultVideoRom;
        string videoDescription = defaultVideoRom is not null ? "Enhanced Video ROM (4 KiB)" : "Built-in fallback font";
        if (!string.IsNullOrWhiteSpace(settings.ExtensionRomPath))
        {
            if (TryReadVideoRom(settings.ExtensionRomPath, out byte[] loadedVideo))
            {
                videoRom = loadedVideo;
                videoDescription = Path.GetFileName(settings.ExtensionRomPath);
            }
            else
            {
                error ??= "The selected Apple IIe video ROM is missing or is not 4 KiB.";
            }
        }

        return new Apple2eFirmwareImage(mainRom, videoRom, mainDescription, videoDescription, error);
    }

    private static bool TryRead(string? path, int expectedLength, out byte[] data)
    {
        data = [];
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != expectedLength) return false;
            data = File.ReadAllBytes(path);
            return data.Length == expectedLength;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
