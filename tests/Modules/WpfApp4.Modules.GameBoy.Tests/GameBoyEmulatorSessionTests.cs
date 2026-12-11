using System.Globalization;
using System.ComponentModel;
using System.IO;
using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy.Tests;

public sealed class GameBoyEmulatorSessionTests
{
    [Fact]
    public void Session_Exposes_Dmg_Profile_And_Framebuffer()
    {
        using var session = new GameBoyEmulatorSession(new TestLocalization());
        var pixels = new uint[160 * 144];
        long version = -1;

        Assert.Equal("dmg", session.SelectedProfileId);
        Assert.True(session.SelectProfile("DMG"));
        Assert.False(session.SelectProfile("cgb"));
        Assert.True(session.TryRender(ref version, pixels));
        Assert.False(session.TryRender(ref version, pixels));
        Assert.Equal(160, session.FrameWidth);
        Assert.Equal(144, session.FrameHeight);
    }

    [Fact]
    public void SaveState_Restores_Cpu_And_Rejects_Invalid_Data()
    {
        using var session = new GameBoyEmulatorSession(new TestLocalization());
        session.StepInstruction();
        var expectedPc = session.ReadRegisters().Single(register => register.Name == "PC").Value;
        var state = session.SaveState();
        session.StepInstruction();

        session.LoadState(state);

        Assert.Equal(expectedPc, session.ReadRegisters().Single(register => register.Name == "PC").Value);
        Assert.Throws<InvalidDataException>(() => session.LoadState([1, 2, 3]));
    }

    private sealed class TestLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CurrentCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
