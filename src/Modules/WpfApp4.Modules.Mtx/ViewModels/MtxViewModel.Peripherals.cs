using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.ViewModels;

public sealed partial class MtxViewModel
{
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => [DriveStatus(0), DriveStatus(1)];
    private EmulatorDiskDriveStatus DriveStatus(int drive)
    {
        var (writable, dirty) = _session.DiskFlags(drive);
        return new(drive, _session.DiskPath(drive), writable, dirty);
    }
    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex); NotifyPeripherals(); return result;
    }
    public bool SaveTape(string filePath) => _session.SaveTape(filePath);
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("Mtx_NoTape");
    public bool IsDisk0Inserted => _session.DiskPath(0) is not null;
    public bool IsDisk1Inserted => _session.DiskPath(1) is not null;
    public string Disk0Name => _session.DiskPath(0) is { } path ? Path.GetFileName(path) : Loc.GetString("Mtx_NoDisk");
    public string Disk1Name => _session.DiskPath(1) is { } path ? Path.GetFileName(path) : Loc.GetString("Mtx_NoDisk");
    public override bool LoadTape(string filePath)
    {
        bool result = _session.LoadTape(filePath); NotifyPeripherals(); return result;
    }
    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action); NotifyPeripherals(); return result;
    }
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool result = _session.InsertDisk(filePath, driveIndex); NotifyPeripherals(); return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        bool result = _session.EjectDisk(driveIndex); NotifyPeripherals(); return result;
    }
    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Mtx_TapeBrowseTitle"), Filter = Loc.GetString("Mtx_TapeFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }
    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);
    [RelayCommand]
    private void InsertDisk0() => BrowseDisk(0);
    [RelayCommand]
    private void InsertDisk1() => BrowseDisk(1);
    [RelayCommand]
    private void EjectDisk0() => _ = EjectDisk(0);
    [RelayCommand]
    private void EjectDisk1() => _ = EjectDisk(1);
    [RelayCommand]
    private void SaveDisk0() => _ = SaveDisk(0);
    [RelayCommand]
    private void SaveDisk1() => _ = SaveDisk(1);
    private void BrowseDisk(int drive)
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Mtx_DiskBrowseTitle"), Filter = Loc.GetString("Mtx_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName, drive);
    }
    private void NotifyPeripherals()
    {
        OnPropertyChanged(nameof(DiskDrives));
        OnPropertyChanged(nameof(IsTapeLoaded)); OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(IsDisk0Inserted)); OnPropertyChanged(nameof(Disk0Name));
        OnPropertyChanged(nameof(IsDisk1Inserted)); OnPropertyChanged(nameof(Disk1Name));
        OnPropertyChanged(nameof(MediaError));
    }
}
