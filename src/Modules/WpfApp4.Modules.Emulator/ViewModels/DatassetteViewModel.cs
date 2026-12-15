using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Emulator;

/// <summary>
/// MVVM ViewModel for the Commodore 1530 Datassette (Cassette Deck) control panel.
/// </summary>
public sealed partial class DatassetteViewModel : ObservableObject
{
    private readonly C64EmulatorSession _session;

    public DatassetteViewModel(C64EmulatorSession session, ILocalizationService localizationService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        Loc = localizationService;
        RefreshState();
    }

    public ILocalizationService Loc { get; }

    [ObservableProperty]
    public partial bool HasTape { get; set; }

    [ObservableProperty]
    public partial string TapeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool MotorOn { get; set; }

    [ObservableProperty]
    public partial bool IsMoving { get; set; }

    [ObservableProperty]
    public partial DriveActivity Activity { get; set; }

    [ObservableProperty]
    public partial string ModeText { get; set; } = "Stopped";

    [ObservableProperty]
    public partial string CounterText { get; set; } = "00:00 / 00:00";

    [ObservableProperty]
    public partial double ProgressPercent { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public void RefreshState()
    {
        (bool hasTape, string? name, bool motorOn, CassetteMode mode, TimeSpan pos, TimeSpan len) = _session.WithCassette(deck =>
            deck is null
                ? (false, (string?)null, false, CassetteMode.Stopped, TimeSpan.Zero, TimeSpan.Zero)
                : (deck.HasTape, deck.ImageName, deck.MotorOn, deck.Mode, deck.Position, deck.Length));

        HasTape = hasTape;
        TapeName = string.IsNullOrWhiteSpace(name) ? Loc.GetString("Emulator_NoMediaLoaded") : name;
        MotorOn = motorOn;
        IsMoving = mode == CassetteMode.Rewinding || (motorOn && mode != CassetteMode.Stopped);
        Activity = !IsMoving ? DriveActivity.Idle
            : mode == CassetteMode.Recording ? DriveActivity.Write : DriveActivity.Read;
        ModeText = mode.ToString();
        CounterText = string.Create(CultureInfo.InvariantCulture, $"{pos:mm\\:ss} / {len:mm\\:ss}");
        ProgressPercent = len.TotalSeconds > 0.001
            ? Math.Clamp(pos.TotalSeconds / len.TotalSeconds * 100.0, 0.0, 100.0)
            : 0.0;
    }

    public bool LoadTapeFromPath(string path)
    {
        try
        {
            ErrorMessage = null;
            _session.InsertTape(path);
            RefreshState();
            return true;
        }
        catch (MediaInUseException)
        {
            ErrorMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(path));
            return false;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void DropTape(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) LoadTapeFromPath(path);
    }

    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Emulator_DatassetteBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            Filter = "C64 Tape Images (*.tap;*.t64;*.tzx)|*.tap;*.t64;*.tzx|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            LoadTapeFromPath(dialog.FileName);
        }
    }

    [RelayCommand]
    private void Play()
    {
        ErrorMessage = null;
        _session.WithCassette(deck => deck.Play());
        RefreshState();
    }

    [RelayCommand]
    private void Stop()
    {
        ErrorMessage = null;
        _session.WithCassette(deck => deck.Stop());
        RefreshState();
    }

    [RelayCommand]
    private void Rewind()
    {
        ErrorMessage = null;
        _session.WithCassette(deck => deck.Rewind());
        RefreshState();
    }

    [RelayCommand]
    private void Eject()
    {
        ErrorMessage = null;
        _session.WithCassette(deck => deck.Eject());
        RefreshState();
    }
}
