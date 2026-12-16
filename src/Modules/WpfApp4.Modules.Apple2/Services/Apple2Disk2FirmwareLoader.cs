using System.IO;
using System.Security.Cryptography;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Modules.Apple2.Services;

internal sealed record Apple2Disk2FirmwareImage(Apple2Disk2Card? Card, string? Error, string? P5Name, string? P6Name);

internal static class Apple2Disk2FirmwareLoader
{
    private const int PromSize = Apple2Disk2Card.PromSize;
    private const string P5_16Sha256 = "DE1E3E035878BAB43D0AF8FE38F5839C527E9548647036598EE6FE7EC74D2A7D";
    private const string P6_16Sha256 = "E5E30615040567C1E7A2D21599681F8DAC820EDBDCDA177B816A64D74B3A12F2";
    private const string P5_13Sha256 = "2D2599521FC5763D4E8C308C2EE7C5C4D5C93785B8FB9A4F7D0381DFD5EB60B6";
    private const string P6_13Sha256 = "383C55F5333CBFDE39DD41528186631E5ACA2EDDFEC30716344F03B6A4D44655";

    public static Apple2Disk2FirmwareImage Load(string? p5Path, string? p6Path)
    {
        if (string.IsNullOrWhiteSpace(p5Path) && string.IsNullOrWhiteSpace(p6Path)) return new(null, null, null, null);
        if (string.IsNullOrWhiteSpace(p5Path) || string.IsNullOrWhiteSpace(p6Path))
            return new(null, "Both Disk II PROM files are required.", Name(p5Path), Name(p6Path));
        if (!TryReadProm(p5Path, out byte[] p5, out string p5Hash)
            || !TryReadProm(p6Path, out byte[] p6, out string p6Hash))
            return new(null, "The selected files are not recognized 256-byte Disk II PROMs.", Name(p5Path), Name(p6Path));
        int sectorsPerTrack = (p5Hash, p6Hash) switch
        {
            (P5_16Sha256, P6_16Sha256) => 16,
            (P5_13Sha256, P6_13Sha256) => 13,
            _ => 0
        };
        if (sectorsPerTrack == 0)
            return new(null, "The selected files are not a matching 13-sector or 16-sector Disk II P5/P6 PROM pair.", Name(p5Path), Name(p6Path));
        return new(new Apple2Disk2Card(p5, p6, sectorsPerTrack), null, Name(p5Path), Name(p6Path));
    }

    private static bool TryReadProm(string path, out byte[] data, out string hash)
    {
        data = [];
        hash = string.Empty;
        try
        {
            data = File.ReadAllBytes(path);
            if (data.Length != PromSize) return false;
            hash = Convert.ToHexString(SHA256.HashData(data));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static string? Name(string? path) => string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);
}
