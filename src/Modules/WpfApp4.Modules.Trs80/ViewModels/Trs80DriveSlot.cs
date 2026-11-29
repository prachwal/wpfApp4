using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.ViewModels;

/// <summary>One of the four drive positions on the Expansion Interface, as the panel shows it.</summary>
public sealed partial class Trs80DriveSlot : ObservableObject
{
    private readonly Trs80ViewModel _owner;

    internal Trs80DriveSlot(Trs80ViewModel owner, int number)
    {
        _owner = owner;
        Number = number;
    }

    public int Number { get; }

    public string Title => _owner.Loc.Format("Trs80_DriveSlotFormat", Number);

    public string InsertText => _owner.Loc.GetString("Trs80_InsertDiskButton");

    public string EjectText => _owner.Loc.GetString("Trs80_EjectDiskButton");

    public string ConnectedText => _owner.Loc.GetString("Trs80_DriveFittedLabel");

    public string WritableText => _owner.Loc.GetString("Trs80_DiskWritableLabel");

    /// <summary>A drive can be fitted only while the interface is there.</summary>
    public bool CanConnect => _owner.HasExpansionInterface;

    public bool CanUseDisk => _owner.ReadSlot(Number).IsConnected;

    public bool HasDisk => _owner.ReadSlot(Number).Name is not null;

    /// <summary>Fitting or removing a drive turns the machine off and on.</summary>
    public bool IsConnected
    {
        get => _owner.ReadSlot(Number).IsConnected;
        set
        {
            _ = _owner.SetDriveConnected(Number, value);
            Refresh();
        }
    }

    public bool IsWritable
    {
        get => _owner.ReadSlot(Number).IsWritable;
        set
        {
            _ = _owner.SetDiskWritable(Number, value);
            Refresh();
        }
    }

    public string StatusText => _owner.DescribeDrive(Number);

    internal void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private void Insert() => _owner.ChooseDisk(Number);

    [RelayCommand]
    private void Eject() => _ = _owner.EjectDisk(Number);
}
