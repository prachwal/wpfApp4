using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Modules.Zx81.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx81.Tests;

public sealed class Zx81BasicTapeTests
{
    [LocalZx81RomFact]
    public void BasicSaveAndLoadRestoresProgramFromRecordedTape()
    {
        string tape = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.p81");
        File.WriteAllBytes(tape, [0]);
        try
        {
            using Zx81EmulatorSession session = new(new TestLocalization());
            Assert.True(session.EnsureInitialized());
            RunFrames(session, 20);
            Assert.True(session.TypeText("10 PRINT 6*7\n"));
            RunFrames(session, 20);
            Assert.True(session.LoadTape(tape));
            Assert.True(session.TapeRecord());
            Assert.True(session.TypeText("SAVE \"TEST\"\n"));
            RunFrames(session, 3000);
            Assert.True(session.TapeStop());
            Assert.True(session.HasUnsavedTape);
            Assert.True(session.TapeEject());
            Assert.False(session.HasUnsavedTape);
            Assert.True(new FileInfo(tape).Length > 1);

            Assert.True(session.TypeText("NEW\n"));
            Assert.True(session.TypeText("LIST\n"));
            Assert.DoesNotContain("6*7", session.ReadScreenText(), StringComparison.Ordinal);
            Assert.True(session.TypeText("RUN\n"));
            Assert.DoesNotContain("42", session.ReadScreenText(), StringComparison.Ordinal);
            session.PowerCycle();
            RunFrames(session, 20);
            Assert.True(session.LoadTape(tape));
            Assert.True(session.TapePlay());
            Assert.True(session.TypeText("LOAD \"TEST\"\n"));
            RunFrames(session, 1000);
            Assert.True(session.TapeStop());
            Assert.True(session.TypeText("RUN\n"));
            RunFrames(session, 20);
            Assert.Contains("42", session.ReadScreenText(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(tape);
        }
    }

    private static void RunFrames(Zx81EmulatorSession session, int frames)
    {
        for (int i = 0; i < frames; i++) session.StepFrame();
    }

    private sealed class TestLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}

public sealed class LocalZx81RomFactAttribute : FactAttribute
{
    public LocalZx81RomFactAttribute()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "zx81", "zx81.rom"))) return;
        Skip = "Local file required: roms/zx81/zx81.rom";
    }
}
