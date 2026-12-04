using System.ComponentModel;
using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules.Configurator.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Configurator.Tests;

internal sealed class FakeLocalization : ILocalizationService
{
    public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

    public string this[string key] => key;

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

    public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }

    public string GetString(string key) => key;

    public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";

    public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

    public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
}

/// <summary>A machine with a configuration: stores what it is given, resets to it, and can refuse like the PC does.</summary>
internal sealed class FakeConfigurableMachine : IEmulatorRuntimeController, IEmulatorConfigurationController, INotifyPropertyChanged
{
    public FakeConfigurableMachine(ConfigurationCatalog catalog, MachineConfiguration configuration)
    {
        Catalog = catalog;
        Configuration = configuration;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ConfigurationCatalog Catalog { get; }

    public MachineConfiguration Configuration { get; private set; }

    public MachineConfiguration? ActiveConfiguration { get; set; }

    public string? ConfigurationRefusal { get; set; }

    public int Resets { get; private set; }

    public string MachineId => "fake";

    public bool IsPoweredOn { get; set; } = true;

    public bool IsRunning => IsPoweredOn;

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        if (Catalog.Board(configuration.BoardKey) is null)
        {
            return false;
        }

        Configuration = configuration;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Configuration)));
        return true;
    }

    public bool Reset()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        Resets++;
        if (ConfigurationRefusal is null)
        {
            ActiveConfiguration = Configuration;
        }

        return true;
    }

    public EmulatorRuntimeStatus GetStatus() => new("fake", "Fake", IsRunning, null, null, null, null, IsPoweredOn);

    public bool PowerOn() => IsPoweredOn = true;

    public bool PowerOff() => !(IsPoweredOn = false);

    public bool Start() => true;

    public bool Stop() => true;

    public bool InsertDisk(string filePath, int driveIndex = 0) => false;

    public bool EjectDisk(int driveIndex = 0) => false;

    public bool LoadTape(string filePath) => false;

    public bool TapeControl(string action) => false;

    public bool SendText(string text) => false;
}

internal sealed class FakeMachines : IConfigurableMachines
{
    public List<ConfigurableMachine> Items { get; } = [];

    public event Action? Changed;

    public IReadOnlyList<ConfigurableMachine> List() => [.. Items];

    public void Raise() => Changed?.Invoke();
}

internal sealed class FakeDialogs : IConfigurationFileDialogs
{
    public string? ImportPath { get; set; }

    public string? ExportPath { get; set; }

    public string? ChooseImport() => ImportPath;

    public string? ChooseExport(string suggestedName) => ExportPath;
}

/// <summary>A small board: two slots (8-bit and 16-bit), a video card with a jumper, two serial cards on the same ports, one device.</summary>
internal static class TestCatalog
{
    private static readonly ResourceSpec Com1 = new([new IoRange(0x3F8, 0x3FF)], 4);

    public static ConfigurationCatalog Build() => new("fake",
        [
            new BoardSpec("b1", "Test board",
                [new SlotSpec("slot1", SlotBus.Isa8, "Slot 1"), new SlotSpec("slot2", SlotBus.Isa16, "Slot 2")],
                [64, 128], 128, [1000, 2000], 1000,
                Parameters: [new ParameterSpec("cpu", "Param_Cpu", ParameterKind.Model, [new("a", "Opt_A"), new("b", "Opt_B")], "a")]),
        ],
        [
            new ComponentDescriptor("video", ComponentCategory.Video, "VID", "Card_Video", "Card_Video_Desc", SlotBus.Isa8, "video", ["b1"], [],
                Jumpers: [new JumperSpec("port", "Jumper_Port", [new JumperOption("0x3B0", "3B0", new ResourceSpec([new IoRange(0x3B0, 0x3BF)])), new JumperOption("0x3D0", "3D0", new ResourceSpec([new IoRange(0x3D0, 0x3DF)]))], "0x3B0")]),
            new ComponentDescriptor("serial", ComponentCategory.Serial, "SER", "Card_Serial", "Card_Serial_Desc", SlotBus.Isa8, null, ["b1"], [],
                AttachmentPoints: [new AttachmentPointSpec("com", AttachmentKinds.Serial, "COM")], Resources: Com1),
            new ComponentDescriptor("serial2", ComponentCategory.Serial, "SER2", "Card_Serial2", "Card_Serial2_Desc", SlotBus.Isa8, null, ["b1"], [], Resources: Com1),
        ],
        [new AttachmentDescriptor("mouse", AttachmentKinds.Serial, "MOU", "Dev_Mouse", "Dev_Mouse_Desc", [])],
        [new MachineConfiguration("preset-one", "Preset one", "b1", [new PlacedComponent("video", "slot1")], BuiltIn: true)]);

    public static MachineConfiguration Start(params PlacedComponent[] cards) => new("start", "Start", "b1", cards);
}
