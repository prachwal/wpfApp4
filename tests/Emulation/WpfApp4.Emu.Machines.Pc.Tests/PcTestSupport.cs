using System.Text;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Pomocnicze odczyty dla testów PC: tekst ekranu tekstowego i lokalne obrazy dyskietek (nie są w repo).</summary>
internal static class PcTestSupport
{
    /// <summary>Szukane lokalne obrazy 360 KB (DOS): zmienna WPFAPP4_PC_DOS360, potem znane lokalne kopie.</summary>
    private static readonly string[] Dos360Candidates =
    [
        @"C:\Users\przem\source\wpf-app\media\dos\packages\pc-dos-3.30\IBM330_1.IMA",
    ];

    public static string? FindDos360Image()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("WPFAPP4_PC_DOS360");
        if (!string.IsNullOrWhiteSpace(fromEnvironment) && File.Exists(fromEnvironment)) return fromEnvironment;
        return Dos360Candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Szukany lokalny obraz dyskietki FreeDOS 1,44 MB: zmienna WPFAPP4_PC_AT_FLOPPY144, potem znana lokalna kopia.</summary>
    public static string? FindFloppyImage144()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("WPFAPP4_PC_AT_FLOPPY144");
        if (!string.IsNullOrWhiteSpace(fromEnvironment) && File.Exists(fromEnvironment)) return fromEnvironment;
        return FloppyCandidates144.FirstOrDefault(File.Exists);
    }

    private static readonly string[] FloppyCandidates144 =
    [
        @"C:\Users\przem\source\wpf-app\images\ibm-pc-5150\freedos-floppy-144.img",
    ];

    /// <summary>Szukany lokalny obraz dysku AT: zmienna WPFAPP4_PC_AT_HDD, potem znana lokalna kopia (FreeDOS 10 MB, 306/4/17).</summary>
    public static string? FindAtHardDiskImage()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("WPFAPP4_PC_AT_HDD");
        if (!string.IsNullOrWhiteSpace(fromEnvironment) && File.Exists(fromEnvironment)) return fromEnvironment;
        return AtHardDiskCandidates.FirstOrDefault(File.Exists);
    }

    private static readonly string[] AtHardDiskCandidates =
    [
        @"C:\Users\przem\source\wpf-app\images\ibm-pc-5150\freedos-hdd-10mb.img",
    ];

    /// <summary>Plik z roms/&lt;folder&gt; szukany w górę od katalogu testu (ROM-y są lokalne, poza repo); null, gdy go nie ma.</summary>
    public static string? FindRom(string folder, string file)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", folder, file);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public static string ScreenText(PcVideo video)
    {
        var builder = new StringBuilder();
        var cells = video.TextCells;
        for (var row = 0; row < PcVideo.Rows; row++)
        {
            for (var column = 0; column < PcVideo.Columns; column++)
            {
                var value = cells[row * PcVideo.Columns + column];
                builder.Append(value is >= 0x20 and < 0x7F ? (char)value : ' ');
            }
            builder.Append('\n');
        }
        return builder.ToString();
    }
}
