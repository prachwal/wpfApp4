using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Svi.ViewModels;

public sealed partial class SviViewModel
{
    private readonly ExpansionSet<SviViewModel> _expansions;
    public SerialPortViewModel Serial { get; }
    public override PrinterPanelViewModel PrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
    public bool DiskControllerAttached => _session.DiskControllerAttached;
    public bool SerialCardAttached => _session.SerialCardAttached;
    public bool PrinterCardAttached => _session.PrinterCardAttached;
    public bool SetSerialCard(bool attached) { bool result = _session.SetSerialCard(attached); NotifyPeripherals(); return result; }
    public bool SetPrinterCard(bool attached) { bool result = _session.SetPrinterCard(attached); NotifyPeripherals(); return result; }
    public bool SetDiskController(bool attached)
    {
        bool result = _session.SetDiskController(attached);
        NotifyPeripherals();
        return result;
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex);
        NotifyPeripherals();
        return result;
    }
    public bool IsDisk0Inserted => DiskDrives[0].Path is not null;
    public bool IsDisk1Inserted => DiskDrives[1].Path is not null;
    public string Disk0Name => DiskDrives[0].Path is { } path ? Path.GetFileName(path) : Loc.GetString("Svi_NoDisk");
    public string Disk1Name => DiskDrives[1].Path is { } path ? Path.GetFileName(path) : Loc.GetString("Svi_NoDisk");
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("Svi_NoTape");
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyPeripherals();
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        bool result = _session.EjectDisk(driveIndex);
        NotifyPeripherals();
        return result;
    }
    public override bool LoadTape(string filePath)
    {
        bool result = _session.LoadTape(filePath);
        NotifyPeripherals();
        return result;
    }
    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action);
        NotifyPeripherals();
        return result;
    }
    private void NotifyPeripherals()
    {
        OnPropertyChanged(nameof(DiskControllerAttached));
        OnPropertyChanged(nameof(SerialCardAttached));
        OnPropertyChanged(nameof(PrinterCardAttached));
        OnPropertyChanged(nameof(DiskDrives));
        OnPropertyChanged(nameof(IsDisk0Inserted));
        OnPropertyChanged(nameof(IsDisk1Inserted));
        OnPropertyChanged(nameof(Disk0Name));
        OnPropertyChanged(nameof(Disk1Name));
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(MediaError));
    }
    protected override void OnMachineTick()
    {
        NotifyPeripherals();
        OnPropertyChanged(nameof(PrinterStatus));
        PrinterPanel.Refresh();
    }
    private void BrowseDisk(int drive)
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Svi_DiskBrowseTitle"), Filter = Loc.GetString("Svi_DiskFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName, drive);
    }
    [RelayCommand] private void InsertDisk0() => BrowseDisk(0);
    [RelayCommand] private void InsertDisk1() => BrowseDisk(1);
    [RelayCommand] private void EjectDisk0() => _ = EjectDisk(0);
    [RelayCommand] private void EjectDisk1() => _ = EjectDisk(1);
    [RelayCommand] private void SaveDisk0() => _ = SaveDisk(0);
    [RelayCommand] private void SaveDisk1() => _ = SaveDisk(1);
    [RelayCommand] private void ToggleDiskController() => _ = SetExpansionAttached("svi-fdc", !DiskControllerAttached);
    [RelayCommand] private void ToggleSerialCard() => _ = SetExpansionAttached("sv-805", !SerialCardAttached);
    [RelayCommand] private void TogglePrinterCard() => _ = SetExpansionAttached("sv-802", !PrinterCardAttached);
    [RelayCommand] private void BrowseTape()
    {
        OpenFileDialog dialog = new() { Title = Loc.GetString("Svi_TapeBrowseTitle"), Filter = Loc.GetString("Svi_TapeFilter"), CheckFileExists = true };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }
    [RelayCommand] private void ControlTape(string action) => _ = TapeControl(action);
}
