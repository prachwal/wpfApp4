using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Console6502;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules.Console6502.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Console 6502 screen: the shared raster machine screen plus raw program loading.</summary>
public sealed partial class Console6502ViewModel : RasterMachineViewModel, IEmulatorProgramController, IEmulatorConfigurationController, IEmulatorPortsController
{
    private readonly Console6502EmulatorSession _session;
    private MachineConfiguration _configuration;
    private MachineConfiguration _active;

    public Console6502ViewModel(
        Console6502EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, userSettingsService, localizationService, "console6502", "Nav_Console6502", "0200", fullscreenService)
    {
        _session = session;
        _configuration = _active = Console6502Configurations.For(session.SelectedProfile);
    }

    public ConfigurationCatalog Catalog => Console6502Configurations.Catalog;
    public MachineConfiguration Configuration => _configuration;
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _active : null;
    public string? ConfigurationRefusal { get; private set; }

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial-terminal", "Serial Terminal", MachinePortKind.Serial, MachinePortGroup.TerminalAscii, "ACIA 6551 / MMIO Console Terminal")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots => [];

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.BoardKey != "console6502") return false;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        return true;
    }

    protected override bool PrepareConfiguration()
    {
        var profile = Console6502Profile.All.FirstOrDefault(item => item.ClockHz == _configuration.NumberParameter(MachineConfiguration.ClockParameter));
        if (profile is null || _configuration.NumberParameter(MachineConfiguration.RamParameter) != 32 || !new ConfigurationValidator(Catalog).Validate(_configuration).IsValid)
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }

        if (_session.SelectedProfile != profile) _ = _session.SelectProfile(profile.Id);
        _active = _configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        return true;
    }

    protected override void OnProfileSelected()
    {
        _configuration = _active = Console6502Configurations.For(_session.SelectedProfile);
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
    }

    protected override void AfterStateRestored()
    {
        OnProfileSelected();
        base.AfterStateRestored();
    }

    public override string StateFileExtension => ".c65state";

    protected override IMachineDebugSession? DebugSession => _session;

    public override string InputLabel => Loc.GetString("Console6502_InputLabel");

    [ObservableProperty]
    public partial string LoadAddressHex { get; set; } = "0200";

    [ObservableProperty]
    public partial string StartAddressHex { get; set; } = string.Empty;

    public string? ProgramError { get; private set; }

    public bool LoadProgram(string filePath, ushort loadAddress, ushort? startAddress = null)
    {
        ProgramError = null;
        if (!IsPoweredOn)
        {
            return FailProgram(Loc.GetString("Machine_PoweredOffBanner"));
        }

        try
        {
            // The file cannot be larger than RAM; check before reading it into memory.
            long length = new FileInfo(filePath).Length;
            if (length is < 1 or > Console6502Machine.RamLength)
            {
                return FailProgram(Loc.GetString("Console6502_ProgramDoesNotFit"));
            }

            _session.LoadProgram(File.ReadAllBytes(filePath), loadAddress, startAddress);
            StatusMessage = Loc.Format("Console6502_ProgramLoadedFormat", Path.GetFileName(filePath), loadAddress.ToString("X4", CultureInfo.InvariantCulture));
            Present();
            return true;
        }
        catch (ArgumentException)
        {
            return FailProgram(Loc.GetString("Console6502_ProgramDoesNotFit"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return FailProgram(Loc.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath)));
        }
    }

    [RelayCommand]
    private void LoadProgramFile()
    {
        if (!TryParseAddress(LoadAddressHex, out ushort load)
            || (!string.IsNullOrWhiteSpace(StartAddressHex) && !TryParseAddress(StartAddressHex, out _)))
        {
            StatusMessage = Loc.GetString("Console6502_BadAddress");
            return;
        }

        ushort? start = TryParseAddress(StartAddressHex, out ushort parsed) ? parsed : null;
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Console6502_ProgramFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadProgram(dialog.FileName, load, start);
        }
    }

    internal static bool TryParseAddress(string text, out ushort address) =>
        ushort.TryParse(text.AsSpan().Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);

    private bool FailProgram(string message)
    {
        ProgramError = message;
        StatusMessage = message;
        return false;
    }
}
