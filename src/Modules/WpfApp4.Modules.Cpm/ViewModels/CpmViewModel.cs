using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Cpm;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules.Cpm.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>CP/M screen: the shared raster machine screen plus drive A: and .COM loading.</summary>
public sealed partial class CpmViewModel : RasterMachineViewModel, IEmulatorProgramController, IEmulatorCopyExpansions, IEmulatorPrinterController, IEmulatorPrinterNotifications, IEmulatorConfigurationController, IEmulatorPortsController
{
    /// <summary>Expansion id that stands for the drive's write enable switch.</summary>
    public const string DriveWriteExpansionId = "drive-a-write";

    private readonly CpmEmulatorSession _session;
    private MachineConfiguration? _lastConfiguration;
    private MachineConfiguration? _lastActiveConfiguration;
    private readonly PrintoutPreviewViewModel _printout;

    private static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    public override PrinterPanelViewModel? PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("console-serial", "Console Serial (BDOS)", MachinePortKind.Serial, MachinePortGroup.TerminalAscii, "ADM-3A / VT-52 Virtual Console Port")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("disk-drives", "Floppy / Disk Drives", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "CP/M Drive A: Host Image / Folder")
    ];

    public CpmViewModel(CpmEmulatorSession session, IUserSettingsService userSettingsService, ILocalizationService localizationService,
        IWindowFullscreenService? fullscreenService = null, IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, "cpm", "Nav_Cpm", "0100", fullscreenService)
    {
        _session = session;
        _printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localizationService, PrinterExpansionChoices,
            SetPrinterPanelSelection, "CpmPrinter", "Cpm", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        OnMachineTick();
    }

    public override string StateFileExtension => ".cpmstate";

    public override string InputLabel => Loc.GetString("Cpm_InputLabel");

    public override string DebuggerButtonText => Loc.GetString("Cpm_DebugButton");

    public ConfigurationCatalog Catalog => CpmConfigurations.Catalog;
    public MachineConfiguration Configuration => _session.Configuration;
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _session.ActiveConfiguration : null;

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        bool stored = _session.SetConfiguration(configuration);
        if (stored) OnPropertyChanged(nameof(Configuration));
        return stored;
    }

    public string? ProgramError { get; private set; }

    [ObservableProperty]
    public partial string DrivePathText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MachineNoteText { get; set; } = string.Empty;

    public bool IsDriveWritable
    {
        get => _session.IsDriveWritable;
        set
        {
            try
            {
                _session.SetDriveWritable(value);
            }
            catch (MediaInUseException)
            {
                ReportDriveInUse(_session.DriveDirectory);
            }

            OnMachineTick();
        }
    }

    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        new(DriveWriteExpansionId, Loc.GetString("Cpm_DriveWritableLabel"), true, _session.IsDriveWritable, null),
        .. PrinterExpansionViewModel.CreateExpansions(PrinterExpansionChoices, true, PrinterStatus?.ProfileId),
    ];

    public IReadOnlyList<string> CopyExpansionIds =>
        [DriveWriteExpansionId, .. PrinterExpansionViewModel.CopyExpansionIds(PrinterExpansionChoices)];

    /// <summary>Unlike plug-in hardware, allowing writes does not restart the machine.</summary>
    public bool SetExpansionAttached(string id, bool attached)
    {
        if (PrinterExpansionViewModel.IsPrinterExpansion(id))
        {
            return PrinterExpansionViewModel.SetAttached(id, attached, SetPrinter);
        }

        if (!string.Equals(id, DriveWriteExpansionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        IsDriveWritable = attached;
        return IsDriveWritable == attached;
    }

    private void ReportDriveInUse(string directory) =>
        StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)));

    /// <summary>The "disk" in drive A: is a folder.</summary>
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool mounted;
        try
        {
            mounted = driveIndex == 0 && _session.MountDrive(filePath);
        }
        catch (MediaInUseException)
        {
            ReportDriveInUse(filePath);
            return false;
        }

        if (!mounted)
        {
            StatusMessage = Loc.GetString("Cpm_FolderNotFound");
            return false;
        }

        StatusMessage = Loc.GetString("Cpm_FolderMounted");
        OnMachineTick();
        return true;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        if (driveIndex != 0)
        {
            return false;
        }

        _session.UseDefaultDrive();
        StatusMessage = string.Empty;
        OnMachineTick();
        return true;
    }

    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.DriveDirectory };

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout() => _session.ClearPrintout();

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    public override PrintoutPreviewViewModel Printout => _printout;

    public bool LoadProgram(string filePath, ushort loadAddress, ushort? startAddress = null)
    {
        ProgramError = null;
        if (!IsPoweredOn)
        {
            return FailProgram(Loc.GetString("Machine_PoweredOffBanner"));
        }

        if (loadAddress != CpmMachine.ProgramAddress || (startAddress ?? CpmMachine.ProgramAddress) != CpmMachine.ProgramAddress)
        {
            return FailProgram(Loc.GetString("Cpm_ProgramAddress"));
        }

        try
        {
            if (new FileInfo(filePath).Length is < 1 or > CpmMachine.MaximumProgramSize)
            {
                return FailProgram(Loc.GetString("Cpm_ProgramDoesNotFit"));
            }

            _session.StartProgram(File.ReadAllBytes(filePath));
            StatusMessage = Loc.Format("Cpm_ProgramStartedFormat", Path.GetFileName(filePath));
            Present();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return FailProgram(Loc.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath)));
        }
    }

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        if (!ReferenceEquals(_lastConfiguration, _session.Configuration))
        {
            _lastConfiguration = _session.Configuration;
            OnPropertyChanged(nameof(Configuration));
        }
        if (!ReferenceEquals(_lastActiveConfiguration, ActiveConfiguration))
        {
            _lastActiveConfiguration = ActiveConfiguration;
            OnPropertyChanged(nameof(ActiveConfiguration));
        }
        DrivePathText = _session.DriveDirectory;
        OnPropertyChanged(nameof(IsDriveWritable));
        MachineNoteText = _session.IsHalted ? Loc.GetString("Cpm_Halted") : string.Empty;
    }

    private bool SetPrinter(string profileId, bool attached)
    {
        bool success = attached
            ? _session.SetPrinter(profileId)
            : PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);
        NotifyPrinterProperties();
        return success;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId)
            ? PrinterStatus is null || _session.SetPrinter(null)
            : _session.SetPrinter(profileId);
        NotifyPrinterProperties();
        return success;
    }

    private void NotifyPrinterProperties()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        PrinterPanel?.Refresh();
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(Expansions));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session.PrinterChanged -= OnSessionPrinterChanged;
            PrinterPanel?.Dispose();
        }
        base.Dispose(disposing);
    }

    private bool FailProgram(string message)
    {
        ProgramError = message;
        StatusMessage = message;
        return false;
    }

    [RelayCommand]
    private void MountFolder()
    {
        OpenFolderDialog dialog = new();
        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FolderName);
        }
    }

    [RelayCommand]
    private void DefaultFolder() => _ = EjectDisk();

    [RelayCommand]
    private void LoadProgramFile()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Cpm_ProgramFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadProgram(dialog.FileName, CpmMachine.ProgramAddress);
        }
    }

    [RelayCommand]
    private void SendControlC() => _ = SendText("\u0003");
}
