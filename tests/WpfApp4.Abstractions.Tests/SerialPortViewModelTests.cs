using System.ComponentModel;
using System.Globalization;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class SerialPortViewModelTests
{
    private sealed class Silent : ISerialPeripheral
    {
        public string Status => "silent";

        public void Receive(byte value) { }

        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }

        public void Dispose() { }
    }

    private sealed class SilentFactory : ISerialPeripheralFactory
    {
        public string Id => "silent";

        public string NameKey => "Silent";

        public ISerialPeripheral Create() => new Silent();
    }

    private sealed class Texts : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;

        public string this[string key] => key;

        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }

        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

        public string GetString(string key) => key;

        public string Format(string key, params object[] args) => key;

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName) { }
    }

    private sealed class Clock : TimeProvider
    {
        private long _now = 1_000_000;

        public override long TimestampFrequency => 1_000;

        public override long GetTimestamp() => _now;

        public void Advance(int milliseconds) => _now += milliseconds;
    }

    [Fact]
    public void Panel_ShowsOnlyTheNewestOutput_WhileTheTranscriptKeepsAll()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        _ = panel.AttachSerialDevice("silent");

        for (var i = 0; i < 20_000; i++) link.FromMachine((byte)'a');
        link.FromMachine((byte)'Z');
        panel.ClearSerialOutput();
        for (var i = 0; i < 20_000; i++) link.FromMachine((byte)'a');
        link.FromMachine((byte)'Z');
        _ = panel.AttachSerialDevice("silent");
        _ = panel.AttachSerialDevice(null);

        Assert.Equal(SerialPortViewModel.MaxShownOutput, panel.OutputText.Length);
        Assert.EndsWith("Z", panel.OutputText, StringComparison.Ordinal);
        Assert.Equal(20_001, panel.ReadSerialOutput().Length);
    }

    [Fact]
    public void Panel_RewritesItsTextOnlyAFewTimesASecond()
    {
        Clock clock = new();
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true, clock);
        _ = panel.AttachSerialDevice("silent");
        clock.Advance(1_000);
        link.FromMachine((byte)'a');
        panel.Refresh();
        Assert.Equal("a", panel.OutputText);

        link.FromMachine((byte)'b');
        clock.Advance(16);
        panel.Refresh();
        Assert.Equal("a", panel.OutputText);

        clock.Advance(250);
        panel.Refresh();
        Assert.Equal("ab", panel.OutputText);

        panel.ClearSerialOutput();
        Assert.Equal(string.Empty, panel.OutputText);
    }

    [Fact]
    public void Configure_ChangesTheSettings_AndRefusesRubbish()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);

        Assert.True(panel.ConfigureSerial(1200, "7E1", true));
        Assert.Equal(new SerialConfiguration(1200, "7E1", true), panel.Configuration);

        Assert.False(panel.ConfigureSerial(0, "8N1", false));
        Assert.False(panel.ConfigureSerial(1200, "9N1", false));
        Assert.Equal(new SerialConfiguration(1200, "7E1", true), panel.Configuration);
    }

    [Fact]
    public void SelectingInThePanel_Configures()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);

        panel.SelectedBaud = 9600;

        Assert.Equal(9600, panel.Configuration.Baud);
    }

    [Fact]
    public void LinesText_ShowsDots()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        _ = panel.AttachSerialDevice("silent");

        link.SetComputerLines(new(true, false));
        panel.Refresh();

        Assert.StartsWith("DTR● RTS○", panel.LinesText, StringComparison.Ordinal);
    }
}
