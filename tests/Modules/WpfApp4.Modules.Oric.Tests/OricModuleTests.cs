using System.ComponentModel;
using System.Globalization;
using WpfApp4.Modules.Oric.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Oric.Tests;

public class OricModuleTests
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
    public void OricModuleHasCorrectIdAndOrder()
    {
        var module = new OricModule();
        Assert.Equal("oric", OricModule.ModuleId);
        Assert.Equal("oric", module.Presentation.Id);
        Assert.Equal("Nav_Oric", module.Presentation.NavigationLabelKey);
        Assert.Equal(83, module.Presentation.Order);
    }

    [Fact]
    public void OricSessionSupportsProfilesSaveStateAndDebugger()
    {
        using var session = new OricEmulatorSession(new StubLocalizationService());

        Assert.Equal(240, session.FrameWidth);
        Assert.Equal(224, session.FrameHeight);
        Assert.Equal(50, session.FramesPerSecond);
        Assert.Equal("MOS 6502", session.CpuArchitecture);
        Assert.Equal(["oric-atmos", "oric-1"], session.AvailableProfileIds);
        Assert.Equal("oric-atmos", session.SelectedProfileId);

        Assert.False(session.StepFrame());
        Assert.NotEmpty(session.ReadRegisters());
        Assert.Contains("ORIC EXTENDED BASIC V1.1", session.ReadScreenText());

        string disasm = session.DisassembleAt(0xF000, 3);
        Assert.Contains("CLI", disasm);

        Assert.True(session.SelectProfile("oric-1"));
        Assert.Equal("oric-1", session.SelectedProfileId);
        Assert.Contains("ORIC-1 BASIC V1.0", session.ReadScreenText());

        byte[] saved = session.SaveState();
        Assert.True(session.SelectProfile("oric-atmos"));
        session.LoadState(saved);
        Assert.Equal("oric-1", session.SelectedProfileId);
    }
}
