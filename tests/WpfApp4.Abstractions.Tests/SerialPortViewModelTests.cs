using System.ComponentModel;
using System.Globalization;
using WpfApp4.Emu.Abstractions.Serial;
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

        public int FormatCalls { get; private set; }

        public string Format(string key, params object[] args)
        {
            FormatCalls++;
            return string.Format(CultureInfo.InvariantCulture, key == "Serial_Errors" ? "Errors: framing {0}, parity {1}" : key, args);
        }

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

    private sealed class FileSilent : ISerialPeripheral, ISerialFileDevice
    {
        public string? OutputPath { get; private set; }

        public string? InputPath { get; private set; }

        public string Status => "file";

        public void Receive(byte value) { }

        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }

        public bool SetOutputPath(string? path)
        {
            OutputPath = path;
            return true;
        }

        public bool SetInputPath(string? path)
        {
            InputPath = path;
            return true;
        }

        public void Dispose() { }
    }

    private sealed class FileFactory : ISerialPeripheralFactory
    {
        public string Id => "fakefile";

        public string NameKey => "Serial_Device_File";

        public ISerialPeripheral Create() => new FileSilent();
    }

    [Fact]
    public void Panel_ShowsTheFileRows_OnlyWhileAFileDeviceIsPlugged()
    {
        using SerialLink link = new([new FileFactory(), new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);

        _ = panel.AttachSerialDevice("fakefile");
        panel.Refresh();
        Assert.True(panel.ShowsFileDevice);
        Assert.Equal("Serial_File_None", panel.FileOutputText);

        _ = link.AttachedPeripheral<ISerialFileDevice>()!.SetOutputPath("out.txt");
        panel.Refresh();
        Assert.Equal("out.txt", panel.FileOutputText);

        _ = panel.AttachSerialDevice("silent");
        panel.Refresh();
        Assert.False(panel.ShowsFileDevice);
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

    private sealed class ModemSilent : ISerialPeripheral, ISerialModemLines
    {
        public string Status => "modem";

        public SerialDeviceLines Lines { get; } = new(false, true, false, true);

        public void OnComputerLines(SerialControlLines lines) { }

        public void Receive(byte value) { }

        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }

        public void Dispose() { }
    }

    private sealed class ModemFactory : ISerialPeripheralFactory
    {
        public string Id => "modem";

        public string NameKey => "Silent";

        public ISerialPeripheral Create() => new ModemSilent();
    }

    private sealed class LinePort : ISerialMachinePort
    {
        public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;

        public bool HonorRts { get; set; }

        public bool WirePlug { get; set; }

        public SerialControlLines ComputerLines => default;

        public event Action<SerialByte>? FarReceived { add { } remove { } }

        public bool TrySendToComputer(byte value) => true;

        public void DiscardPending() { }

        public void SetDeviceLines(SerialDeviceLines? lines) { }
    }

    [Fact]
    public void LinesText_ShowsEachLineInItsOwnPlace()
    {
        using SerialLink link = new([new ModemFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        _ = panel.AttachSerialDevice("modem");

        link.SetComputerLines(new(false, true));
        panel.Refresh();

        Assert.Equal("DTR○ RTS● CTS○ DSR● DCD○ RI●", panel.LinesText);
    }

    [Fact]
    public void Refresh_WithNoChange_DoesNotLayOutTheLinesOrErrorsAgain()
    {
        using SerialLink link = new([new SilentFactory()]);
        Texts texts = new();
        using SerialPortViewModel panel = new(link, texts, () => true);
        int formatted = texts.FormatCalls;

        for (int tick = 0; tick < 100; tick++)
        {
            panel.Refresh();
        }

        Assert.Equal(formatted, texts.FormatCalls);
    }

    [Fact]
    public void ErrorsText_CountsFramingAndParityErrors()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);

        link.FromMachine(new SerialByte(0x41, true, false));
        link.FromMachine(new SerialByte(0x42, true, false));
        link.FromMachine(new SerialByte(0x43, false, true));
        panel.Refresh();

        Assert.Equal("Errors: framing 2, parity 1", panel.ErrorsText);
    }

    [Fact]
    public void ConfigureSerial_ReturnsFalseWithoutAPort_AndKeepsTheSettings()
    {
        bool available = true;
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => available);
        Assert.True(panel.ConfigureSerial(1200, "7E1", true));

        available = false;

        Assert.False(panel.ConfigureSerial(9600, "8N1", false));
        Assert.Equal(new SerialConfiguration(1200, "7E1", true), panel.Configuration);
    }

    [Fact]
    public void ShowsLegacyNote_OnlyAfterABytePortHasBeenServed()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        SerialSocket socket = new() { Link = link };

        panel.Refresh();
        Assert.False(panel.ShowsLegacyNote);

        _ = panel.AttachSerialDevice("silent");
        panel.Refresh();
        Assert.False(panel.ShowsLegacyNote);

        socket.Serve(new object(), handler => () => { }, _ => true);
        panel.Refresh();
        Assert.True(panel.ShowsLegacyNote);

        socket.Serve(new LinePort());
        panel.Refresh();
        Assert.False(panel.ShowsLegacyNote);
    }

    [Fact]
    public void ShowsLegacyNote_HiddenOnceTheDeviceIsUnplugged()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        SerialSocket socket = new() { Link = link };
        _ = panel.AttachSerialDevice("silent");
        socket.Serve(new object(), handler => () => { }, _ => true);
        panel.Refresh();
        Assert.True(panel.ShowsLegacyNote);

        _ = panel.AttachSerialDevice(null);
        panel.Refresh();

        Assert.False(panel.ShowsLegacyNote);
    }

    [Fact]
    public void ServingNoPort_DoesNotCountAsBytesOnly()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        SerialSocket socket = new() { Link = link };
        _ = panel.AttachSerialDevice("silent");

        socket.Serve(null, handler => () => { }, _ => true);
        panel.Refresh();

        Assert.Equal(SerialRoute.Unknown, link.Route);
        Assert.False(panel.ShowsLegacyNote);
    }

    [Fact]
    public void ExternalConfigure_RaisesTheComboBoxPropertiesOnTheNextRefresh()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        List<string?> changed = [];
        panel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        link.Configure(new SerialLineSettings(9600, 7, SerialParity.Even, 2), true);
        panel.Refresh();

        Assert.Contains(nameof(SerialPortViewModel.SelectedBaud), changed);
        Assert.Contains(nameof(SerialPortViewModel.SelectedFormat), changed);
        Assert.Contains(nameof(SerialPortViewModel.UseRtsCts), changed);
    }

    [Fact]
    public void SelectingFormatAndFlowInThePanel_ConfiguresTheLink()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);

        panel.SelectedFormat = "7O1";
        panel.UseRtsCts = true;

        Assert.Equal("7O1", link.Settings.Format);
        Assert.True(link.RtsCtsFlow);
    }

    private static readonly int[] ExpectedBauds = [50, 110, 300, 600, 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400];

    private static readonly string[] ExpectedFormats = ["8N1", "8N2", "8E1", "8O1", "7E1", "7O1", "7N2"];

    [Fact]
    public void PanelLists_MatchTheValuesMcpAccepts()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);

        Assert.Equal(ExpectedBauds, panel.BaudRates);
        Assert.Equal(ExpectedFormats, panel.Formats);
    }

    private sealed class LineRecorder : ISerialPeripheral, ISerialModemLines
    {
        public List<SerialControlLines> Delivered { get; } = [];

        public string Status => "recorder";

        public SerialDeviceLines Lines { get; } = new(false, true, false, true);

        public void OnComputerLines(SerialControlLines lines) => Delivered.Add(lines);

        public void Receive(byte value) { }

        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }

        public void Dispose() { }
    }

    private sealed class LineRecorderFactory : ISerialPeripheralFactory
    {
        public LineRecorder Device { get; } = new();

        public string Id => "recorder";

        public string NameKey => "Silent";

        public ISerialPeripheral Create() => Device;
    }

    private sealed class ScriptedLinePort : ISerialMachinePort
    {
        public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;

        public bool HonorRts { get; set; }

        public bool WirePlug { get; set; }

        public SerialControlLines ComputerLines { get; set; }

        public event Action<SerialByte>? FarReceived { add { } remove { } }

        public bool TrySendToComputer(byte value) => true;

        public void DiscardPending() { }

        public void SetDeviceLines(SerialDeviceLines? lines) { }
    }

    [Fact]
    public void Serve_NullAfterALinePort_LowersTheComputerLinesOnce()
    {
        LineRecorderFactory factory = new();
        using SerialLink link = new([factory]);
        Assert.True(link.Attach("recorder"));
        SerialSocket socket = new() { Link = link };
        ScriptedLinePort port = new() { ComputerLines = new(true, true) };

        socket.Serve(port);
        Assert.True(link.Lines.Dtr);
        Assert.True(link.Lines.Rts);

        socket.Serve((ISerialMachinePort?)null);

        Assert.False(link.Lines.Dtr);
        Assert.False(link.Lines.Rts);
        Assert.Equal(new SerialControlLines(true, true), factory.Device.Delivered[0]);
        Assert.Equal(default(SerialControlLines), factory.Device.Delivered[1]);

        socket.Serve((ISerialMachinePort?)null);
        socket.Serve((ISerialMachinePort?)null);

        Assert.Equal(2, factory.Device.Delivered.Count);
    }

    [Fact]
    public void Serve_FromOneLinePortToAnother_TakesTheNewPortsLines()
    {
        LineRecorderFactory factory = new();
        using SerialLink link = new([factory]);
        Assert.True(link.Attach("recorder"));
        SerialSocket socket = new() { Link = link };

        socket.Serve(new ScriptedLinePort { ComputerLines = new(true, false) });
        Assert.True(link.Lines.Dtr);
        Assert.False(link.Lines.Rts);

        socket.Serve(new ScriptedLinePort { ComputerLines = new(false, true) });

        Assert.False(link.Lines.Dtr);
        Assert.True(link.Lines.Rts);
    }

    private sealed class SwitchableTexts : ILocalizationService
    {
        private string _suffix = "en";

        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;

        public string this[string key] => key;

        public event EventHandler<CultureInfo>? LanguageChanged;

        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

        public string GetString(string key) => $"{key}-{_suffix}";

        public string Format(string key, params object[] args) => key;

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName) { }

        public void Switch(string suffix)
        {
            _suffix = suffix;
            LanguageChanged?.Invoke(this, CultureInfo.InvariantCulture);
        }
    }

    private sealed class TwoInterfaces : ISerialInterfaceSelector
    {
        public IReadOnlyList<string> InterfaceIds { get; } = ["none", "swiftlink-de"];

        public string CurrentInterfaceId => "swiftlink-de";

        public bool SelectInterface(string id) => InterfaceIds.Contains(id);
    }

    [Fact]
    public void LanguageChange_KeepsTheListItemsAndTheSelectedInterface()
    {
        using SerialLink link = new([new SilentFactory()]);
        SwitchableTexts texts = new();
        using SerialPortViewModel panel = new(
            link,
            texts,
            () => true,
            interfaceSelector: new TwoInterfaces(),
            interfaceNameKeys: new Dictionary<string, string> { ["swiftlink-de"] = "Serial_Interface_SwiftLinkDe" });
        var interfaceBefore = panel.SerialInterfaces.Single(o => o.Id == "swiftlink-de");
        var deviceBefore = panel.Devices[0];

        texts.Switch("pl");

        // WPF drops the selection when the items are replaced, so the same instances must stay and only their names change.
        var interfaceAfter = panel.SerialInterfaces.Single(o => o.Id == "swiftlink-de");
        Assert.Same(interfaceBefore, interfaceAfter);
        Assert.Same(deviceBefore, panel.Devices[0]);
        Assert.Equal("Serial_Interface_SwiftLinkDe-pl", interfaceAfter.Name);
        Assert.Equal("Serial_None-pl", panel.Devices[0].Name);
        Assert.Equal("swiftlink-de", panel.SelectedSerialInterfaceId);
    }

    [Fact]
    public void SerialChoice_ToString_ShowsTheNameAndTheId()
    {
        // WpfUiAutomationBridge reads ToString to name combo box items; the id is what select_item matches.
        SerialChoice choice = new("swiftlink-de", "Serial_Interface_SwiftLinkDe", "SwiftLink-232 at $DE00");

        string text = choice.ToString();

        Assert.Contains("SwiftLink-232 at $DE00", text, StringComparison.Ordinal);
        Assert.Contains("swiftlink-de", text, StringComparison.Ordinal);
        Assert.Equal("SwiftLink-232 at $DE00 (swiftlink-de)", text);
    }

    private static void ByteRouteServe(SerialSocket socket, object? port) =>
        socket.Serve(port, _ => () => { }, _ => true);

    [Fact]
    public void Serve_ByteRouteWithoutAPort_LowersTheLinesADrivingLinePortLeftOnce()
    {
        LineRecorderFactory factory = new();
        using SerialLink link = new([factory]);
        Assert.True(link.Attach("recorder"));
        SerialSocket socket = new() { Link = link };
        socket.Serve(new ScriptedLinePort { ComputerLines = new(true, true) });

        ByteRouteServe(socket, null);

        Assert.False(link.Lines.Dtr);
        Assert.False(link.Lines.Rts);
        Assert.Equal(2, factory.Device.Delivered.Count);
        Assert.Equal(default(SerialControlLines), factory.Device.Delivered[1]);

        ByteRouteServe(socket, null);
        Assert.Equal(2, factory.Device.Delivered.Count);
    }

    [Fact]
    public void Serve_BytePortReplacingALinePort_LowersTheLinesOnce()
    {
        LineRecorderFactory factory = new();
        using SerialLink link = new([factory]);
        Assert.True(link.Attach("recorder"));
        SerialSocket socket = new() { Link = link };
        socket.Serve(new ScriptedLinePort { ComputerLines = new(true, true) });

        ByteRouteServe(socket, new object());

        Assert.False(link.Lines.Dtr);
        Assert.False(link.Lines.Rts);
        Assert.Equal(2, factory.Device.Delivered.Count);

        ByteRouteServe(socket, new object());
        Assert.Equal(2, factory.Device.Delivered.Count);
    }

    /// <summary>A combo box keeps showing a value the setter refused unless the property is raised again.</summary>
    [Fact]
    public void RefusedComboValues_ArePushedBackToThePanel()
    {
        using SerialLink link = new([new SilentFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        List<string?> raised = [];
        panel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        panel.SelectedDeviceId = "no-such-device";
        panel.SelectedBaud = 1234;
        panel.SelectedFormat = "9X9";

        Assert.Equal(string.Empty, panel.SelectedDeviceId);
        Assert.Contains(nameof(SerialPortViewModel.SelectedDeviceId), raised);
        Assert.Contains(nameof(SerialPortViewModel.SelectedBaud), raised);
        Assert.Contains(nameof(SerialPortViewModel.SelectedFormat), raised);
    }

    [Fact]
    public void NetworkSwitch_IsOffUntilThePanelTurnsItOn_AndARefusedDialShowsTheReason()
    {
        using SerialLink link = new([new NetworkDeviceFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        _ = panel.AttachSerialDevice("network");
        NetworkDevice device = link.AttachedPeripheral<NetworkDevice>()!;

        Assert.True(panel.ShowsNetworkConsent);
        Assert.False(panel.NetworkConsentAllowed);
        Assert.False(((IEmulatorSerialController)panel).NetworkConsent);

        Assert.True(panel.SendSerial("ATDT 93.184.216.34:23"));
        Assert.Equal(0, device.Dials);
        Assert.True(device.DialRefused);
        panel.Refresh();
        Assert.Equal("Serial_Net_ConsentRequired", panel.NetworkNoticeText);

        panel.NetworkConsentAllowed = true;
        Assert.True(device.NetworkConsent);
        Assert.True(((IEmulatorSerialController)panel).NetworkConsent);
        Assert.True(panel.SendSerial("ATDT 93.184.216.34:23"));
        Assert.Equal(1, device.Dials);
        panel.Refresh();
        Assert.Equal(string.Empty, panel.NetworkNoticeText);
    }

    [Fact]
    public void NetworkSwitch_IsHiddenWithoutANetworkDevice_AndMcpReadsNullThere()
    {
        using SerialLink link = new([new SilentFactory(), new NetworkDeviceFactory()]);
        using SerialPortViewModel panel = new(link, new Texts(), () => true);
        _ = panel.AttachSerialDevice("silent");

        Assert.False(panel.ShowsNetworkConsent);
        Assert.Null(((IEmulatorSerialController)panel).NetworkConsent);
    }

    private sealed class NetworkDevice : ISerialPeripheral, ISerialNetworkConsent, ISerialTextInput
    {
        public int Dials { get; private set; }

        public bool CanCallNetwork => true;

        public bool NetworkConsent { get; private set; }

        public bool DialRefused { get; private set; }

        public string Status => "network";

        public void SetNetworkConsent(bool allowed) => NetworkConsent = allowed;

        public bool Send(string text)
        {
            if (!NetworkConsent)
            {
                DialRefused = true;
                return true;
            }

            DialRefused = false;
            Dials++;
            return true;
        }

        public void Receive(byte value) { }

        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }

        public void Dispose() { }
    }

    private sealed class NetworkDeviceFactory : ISerialPeripheralFactory
    {
        public string Id => "network";

        public string NameKey => "Network";

        public ISerialPeripheral Create() => new NetworkDevice();
    }
}
