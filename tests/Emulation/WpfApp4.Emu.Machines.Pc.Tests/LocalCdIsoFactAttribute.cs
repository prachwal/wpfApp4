namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Skips the test without the local Bochs legacy BIOS or a bootable CD image. The image is named by the environment variable <c>WPFAPP_CD_ISO</c>, or is
/// <c>images/generic-pc-386/msdos622.iso</c> found upward from the test folder (made locally, never in git; the image is a local file, never in git).
/// </summary>
public sealed class LocalCdIsoFactAttribute : FactAttribute
{
    public LocalCdIsoFactAttribute()
    {
        Path = Find();
        _ = new LocalBochs386RomFactAttribute(); // looks the BIOS up
        if (LocalBochs386RomFactAttribute.Path is null) Skip = "Missing local ROM: roms/ibm-pc-386/BIOS-bochs-legacy.bin";
        else if (Path is null) Skip = "Missing local CD image: WPFAPP_CD_ISO or images/generic-pc-386/msdos622.iso";
    }

    public static string? Path { get; private set; }

    private static string? Find()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_CD_ISO") is { Length: > 0 } fromEnvironment && File.Exists(fromEnvironment)) return fromEnvironment;
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = System.IO.Path.Combine(directory.FullName, "images", "generic-pc-386", "msdos622.iso");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
