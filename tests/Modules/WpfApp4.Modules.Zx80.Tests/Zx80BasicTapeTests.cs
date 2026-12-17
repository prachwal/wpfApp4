using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Modules.Zx80.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx80.Tests;

public sealed class Zx80BasicTapeTests
{
    [LocalZx80RomFact]
    public void BasicSaveAndLoadRestoresProgramFromRecordedTape()
    {
        string tape = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.o");
        File.WriteAllBytes(tape, [0]);
        try
        {
            using Zx80EmulatorSession session = new(new TestLocalization());
            Assert.True(session.SelectProfile(Zx80EmulatorSession.Profile16K));
            Assert.True(session.EnsureInitialized());
            RunFrames(session, 20);
            Assert.True(session.TypeText("10 PRINT 6*7\n"));
            RunFrames(session, 20);
            Assert.True(session.LoadTape(tape));
            Assert.True(session.TapeRecord());
            Assert.True(session.TypeText("SAVE\n"));
            RunFrames(session, 600);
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
            RunFrames(session, 200);
            Assert.True(session.LoadTape(tape));
            Assert.True(session.TapePlay());
            Assert.True(session.TypeText("LOAD\n"));
            RunFrames(session, 1000);
            Assert.True(session.TapeStop());
            Assert.True(session.TypeText("RUN\n"));
            RunFrames(session, 10);
            Assert.Contains("42", session.ReadScreenText(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(tape);
        }
    }

    private static void RunFrames(Zx80EmulatorSession session, int frames)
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

public sealed class LocalZx80RomFactAttribute : FactAttribute
{
    public LocalZx80RomFactAttribute()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "zx80", "zx80.rom"))) return;
        Skip = "Local file required: roms/zx80/zx80.rom";
    }
}
