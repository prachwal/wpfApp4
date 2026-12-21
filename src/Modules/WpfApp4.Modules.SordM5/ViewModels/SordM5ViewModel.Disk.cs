using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5.ViewModels;

public sealed partial class SordM5ViewModel
{
    public bool Fd5Attached => _session.Fd5Attached;
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public bool IsDiskInserted => DiskDrives[0].Path is not null;
    public string DiskName => DiskDrives[0].Path is { } path ? Path.GetFileName(path) : Loc.GetString("SordM5_NoDisk");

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
        OnPropertyChanged(nameof(Fd5Attached));
        OnPropertyChanged(nameof(DiskDrives));
        OnPropertyChanged(nameof(IsDiskInserted));
        OnPropertyChanged(nameof(CanToggleFd5));
        OnPropertyChanged(nameof(DiskName));
        OnPropertyChanged(nameof(MediaError));
    }

    [RelayCommand]
    private void BrowseDisk()
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("SordM5_DiskBrowseTitle"), Filter = Loc.GetString("SordM5_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName);
    }

    [RelayCommand] private void RemoveDisk() => _ = EjectDisk();
    [RelayCommand] private void SaveDiskImage() => _ = SaveDisk();
}
