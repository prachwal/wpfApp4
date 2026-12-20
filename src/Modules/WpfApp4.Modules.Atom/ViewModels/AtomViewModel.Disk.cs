using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atom.ViewModels;

public sealed partial class AtomViewModel
{
    public bool DiskControllerAttached => _session.DiskControllerAttached;
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public bool IsDiskInserted => DiskDrives[0].Path is not null;
    public string DiskName => DiskDrives[0].Path is { } path ? Path.GetFileName(path) : Loc.GetString("Atom_NoDisk");
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyDisk();
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        bool result = _session.EjectDisk(driveIndex);
        NotifyDisk();
        return result;
    }
    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex);
        NotifyDisk();
        return result;
    }
    private void NotifyDisk()
    {
        OnPropertyChanged(nameof(DiskControllerAttached));
        OnPropertyChanged(nameof(DiskDrives));
        OnPropertyChanged(nameof(IsDiskInserted));
        OnPropertyChanged(nameof(DiskName));
        OnPropertyChanged(nameof(MediaError));
    }
    [RelayCommand]
    private void BrowseDisk()
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Atom_DiskBrowseTitle"), Filter = Loc.GetString("Atom_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName);
    }
    [RelayCommand] private void RemoveDisk() => _ = EjectDisk();
    [RelayCommand] private void SaveDiskImage() => _ = SaveDisk();
}
