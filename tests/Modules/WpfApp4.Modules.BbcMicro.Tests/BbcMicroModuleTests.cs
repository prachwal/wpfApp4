using System.ComponentModel;
using System.Globalization;
using WpfApp4.Modules.BbcMicro.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.BbcMicro.Tests;

public class BbcMicroModuleTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
#pragma warning disable CS0067
        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler<CultureInfo>? LanguageChanged;
#pragma warning restore CS0067
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    [Fact]
    public void BbcMicroModuleHasCorrectIdAndOrder()
    {
        var module = new BbcMicroModule();
        Assert.Equal("bbcmicro", BbcMicroModule.ModuleId);
        Assert.Equal("bbcmicro", module.Presentation.Id);
        Assert.Equal("Nav_BbcMicro", module.Presentation.NavigationLabelKey);
        Assert.Equal(82, module.Presentation.Order);
    }

    [Fact]
    public void BbcMicroSessionSupportsProfilesSaveStateAndDebugger()
    {
        using var session = new BbcMicroEmulatorSession(new StubLocalizationService());

        Assert.Equal(640, session.FrameWidth);
        Assert.Equal(256, session.FrameHeight);
        Assert.Equal(50, session.FramesPerSecond);
        Assert.Equal("MOS 6502", session.CpuArchitecture);
        Assert.Equal(["bbc-b", "bbc-a"], session.AvailableProfileIds);
        Assert.Equal("bbc-b", session.SelectedProfileId);

        Assert.False(session.StepFrame());
        Assert.NotEmpty(session.ReadRegisters());
        Assert.Contains("Acorn Computer 32K", session.ReadScreenText());

        string disasm = session.DisassembleAt(0xF000, 3);
        Assert.Contains("CLI", disasm);

        Assert.True(session.SelectProfile("bbc-a"));
        Assert.Equal("bbc-a", session.SelectedProfileId);
        Assert.Contains("Acorn Computer 16K", session.ReadScreenText());

        byte[] saved = session.SaveState();
        Assert.True(session.SelectProfile("bbc-b"));
        session.LoadState(saved);
        Assert.Equal("bbc-a", session.SelectedProfileId);
    }
}
