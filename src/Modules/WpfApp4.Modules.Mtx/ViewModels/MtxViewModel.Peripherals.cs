using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.ViewModels;

public sealed partial class MtxViewModel
{
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool FdxAttached => _session.FdxAttached;
    public bool FdxAvailable => _session.FdxAvailable;
    public bool CommunicationsAttached => _session.CommunicationsAttached;
    public bool CanToggleCommunications => !FdxAttached;
    public IReadOnlyList<EmulatorDiskDriveConfiguration> DiskDriveConfigurations => _session.DiskDriveConfigurations;
    public bool ConfigureDiskDrive(EmulatorDiskDriveConfiguration configuration) => _session.ConfigureDiskDrive(configuration);
    internal bool SetCommunicationsAttached(bool attached) => _session.SetCommunicationsAttached(attached);
    internal bool SetFdxAttached(bool attached) => _session.SetFdxAttached(attached);
    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
    public EmulatorHardDisk? HardDisk => _session.HardDisk;
    public string? HardDiskError { get; private set; }
    public bool InsertHardDisk(string filePath, bool writable)
    {
        bool result = _session.InsertHardDisk(filePath, writable);
        HardDiskError = result ? null : MediaInUseException.Describe(_session.LastError, filePath, Loc);
        return result;
    }
    public bool EjectHardDisk()
    {
        bool result = _session.EjectHardDisk();
        HardDiskError = _session.LastError;
        return result;
    }
    private void OnFdxStateChanged() => NotifyFdx();
    private void NotifyFdx()
    {
        OnPropertyChanged(nameof(Expansions));
        OnPropertyChanged(nameof(FdxAttached));
        OnPropertyChanged(nameof(FdxAvailable));
        OnPropertyChanged(nameof(CommunicationsAttached));
        OnPropertyChanged(nameof(CanToggleCommunications));
        NotifyPeripherals();
    }
    [RelayCommand]
    private void ToggleCommunications()
    {
        _ = SetExpansionAttached(MtxExpansions.CommunicationsId, !CommunicationsAttached);
        NotifyFdx();
    }
    [RelayCommand]
    private void ToggleFdx()
    {
        _ = SetExpansionAttached(MtxExpansions.FdxId, !FdxAttached);
        NotifyFdx();
    }
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => Enumerable.Range(0, _session.DiskDriveCount).Select(DriveStatus).ToArray();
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
    public bool IsDisk2Inserted => _session.DiskPath(2) is not null;
    public bool IsDisk3Inserted => _session.DiskPath(3) is not null;
    public bool CanSaveDisk0 => _session.DiskFlags(0).Writable;
    public bool CanSaveDisk1 => _session.DiskFlags(1).Writable;
    public bool CanSaveDisk2 => _session.DiskFlags(2).Writable;
    public bool CanSaveDisk3 => _session.DiskFlags(3).Writable;
    public string Disk2Name => _session.DiskPath(2) is { } path ? Path.GetFileName(path) : Loc.GetString("Mtx_NoDisk");
    public string Disk3Name => _session.DiskPath(3) is { } path ? Path.GetFileName(path) : Loc.GetString("Mtx_NoDisk");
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
    [RelayCommand]
    private void InsertDisk2() => BrowseDisk(2);
    [RelayCommand]
    private void InsertDisk3() => BrowseDisk(3);
    [RelayCommand]
    private void EjectDisk2() => _ = EjectDisk(2);
    [RelayCommand]
    private void EjectDisk3() => _ = EjectDisk(3);
    [RelayCommand]
    private void SaveDisk2() => _ = SaveDisk(2);
    [RelayCommand]
    private void SaveDisk3() => _ = SaveDisk(3);
    private void BrowseDisk(int drive)
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Mtx_DiskBrowseTitle"), Filter = Loc.GetString("Mtx_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName, drive);
    }
    private void NotifyPeripherals()
    {
        OnPropertyChanged(nameof(DiskDrives));
        OnPropertyChanged(nameof(CanSaveDisk0)); OnPropertyChanged(nameof(CanSaveDisk1));
        OnPropertyChanged(nameof(CanSaveDisk2)); OnPropertyChanged(nameof(CanSaveDisk3));
        OnPropertyChanged(nameof(IsTapeLoaded)); OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(IsDisk0Inserted)); OnPropertyChanged(nameof(Disk0Name));
        OnPropertyChanged(nameof(IsDisk1Inserted)); OnPropertyChanged(nameof(Disk1Name));
        OnPropertyChanged(nameof(IsDisk2Inserted)); OnPropertyChanged(nameof(Disk2Name));
        OnPropertyChanged(nameof(IsDisk3Inserted)); OnPropertyChanged(nameof(Disk3Name));
        OnPropertyChanged(nameof(MediaError));
    }
}
