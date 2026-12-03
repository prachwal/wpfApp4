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
