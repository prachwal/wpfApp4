using Microsoft.Win32;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.SinclairQl;

public sealed partial class SinclairQlViewModel : RasterMachineViewModel, IEmulatorMicrodriveController
{
    private readonly SinclairQlEmulatorSession _session;
    public SinclairQlViewModel(SinclairQlEmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, "sinclairql", "Nav_SinclairQl", "000000") => _session = session;
    public override string StateFileExtension => ".qlstate";
    public override string InputLabel => Loc.GetString("SinclairQl_InputLabel");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("SinclairQl_RomReady") : Loc.GetString("SinclairQl_RomMissing");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public IReadOnlyList<EmulatorMicrodrive> Microdrives => _session.Microdrives;
    public string? MicrodriveError => _session.MicrodriveError == MediaInUseException.MessageKey && _session.LastMediaErrorPath is { } path
        ? MediaInUseException.Describe(_session.MicrodriveError, path, Loc)
        : _session.MicrodriveError;

    public bool InsertMicrodriveCartridge(int index, string filePath) => _session.InsertMicrodriveCartridge(index, filePath);
    public bool EjectMicrodriveCartridge(int index) => _session.EjectMicrodriveCartridge(index);
    public bool CreateMicrodriveCartridge(int index, string filePath) => _session.CreateMicrodriveCartridge(index, filePath);
    public bool SaveMicrodriveCartridge(int index) => _session.SaveMicrodriveCartridge(index);
    public bool SetMicrodriveWriteProtection(int index, bool writeProtected) => _session.SetMicrodriveWriteProtection(index, writeProtected);

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial int SelectedDrive { get; set; }

    public IReadOnlyList<string> DriveOptions { get; } = ["mdv1_", "mdv2_"];

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void InsertCartridge()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("SinclairQl_MicrodriveFilter") };
        if (FileDialogs.Show(dialog) && _session.InsertMicrodriveCartridge(SelectedDrive, dialog.FileName))
        {
            StatusMessage = Loc.Format("SinclairQl_MicrodriveInserted", dialog.FileName);
        }
        else if (!string.IsNullOrEmpty(MicrodriveError)) StatusMessage = MicrodriveError;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void EjectCartridge()
    {
        if (!_session.EjectMicrodriveCartridge(SelectedDrive) && !string.IsNullOrEmpty(MicrodriveError)) StatusMessage = MicrodriveError;
    }
}
