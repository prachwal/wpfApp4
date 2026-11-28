using System.IO;
using WpfApp4.Emu.Machines.ZxSpectrum;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>
/// Text typed by the emulator (MCP send_text, the command bar) must reach the original ROM intact.
/// The ROM tracks keys in two KSTATE slots that stay busy for a few frames after release, so
/// back-to-back typing loses characters and merges double letters.
/// </summary>
public sealed class ZxAutoTypingTests(ITestOutputHelper output)
{
    [Theory]
    // 48K starts in keyword mode: after the line number, "e" is the REM keyword and letters follow.
    [InlineData("zx48", "zx-spectrum.rom", 0x3D00, "1ecathelloaabbcc", "1REMcathelloaabbcc")]
    [InlineData("zx128", "zx-spectrum128.rom", 0x7D00, "cat hello aabbcc", "cathelloaabbcc")]
    public void TypeAscii_DeliversEveryCharacterToTheOriginalRom(string modelId, string romName, int fontOffset, string typed, string expected)
    {
        string? path = null;
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null && path is null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "roms", "zxspectrum", romName);
            if (File.Exists(candidate)) path = candidate;
        }

        if (path is null)
        {
            output.WriteLine($"Skipped: roms/zxspectrum/{romName} is required.");
            return;
        }

        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(path), modelId, fontOffset);
        spectrum.Reset();
        spectrum.RunFrames(250);
        if (modelId == "zx128")
        {
            spectrum.Chord("CAPS", "6"); // menu: cursor down to "128 BASIC"
            spectrum.Chord("ENTER");
            spectrum.RunFrames(150);
        }

        spectrum.Bus.Keyboard.TypeAscii(typed);
        spectrum.RunFrames(300);
        Assert.False(spectrum.Bus.Keyboard.IsTyping);

        string screen = new([.. spectrum.ReadScreen().Where(c => !char.IsWhiteSpace(c))]);
        output.WriteLine(screen);
        Assert.Contains(expected, screen, StringComparison.Ordinal);
    }
}
