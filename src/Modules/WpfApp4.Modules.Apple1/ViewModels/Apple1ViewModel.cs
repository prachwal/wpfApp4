using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Modules.Apple1.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Apple I screen: the shared raster machine screen plus the cassette recorder and listing paste.</summary>
public sealed partial class Apple1ViewModel : RasterMachineViewModel
{
    private const long MaxListingBytes = Apple1EmulatorSession.MaxPendingInput;

    private readonly Apple1EmulatorSession _session;
    private readonly IClipboardService? _clipboard;
    private string? _tapePath;

    public Apple1ViewModel(
        Apple1EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IClipboardService? clipboard = null)
        : base(session, userSettingsService, localizationService, "apple1", "Nav_Apple1", "0300")
    {
        _session = session;
        _clipboard = clipboard;
        OnMachineTick();
    }

    public override string StateFileExtension => ".a1state";

    public override string InputLabel => Loc.GetString("Apple1_InputLabel");

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PasteStatusText { get; set; } = string.Empty;

    /// <summary>Which optional ROMs are in use.</summary>
    [ObservableProperty]
    public partial string RomNotesText { get; set; } = string.Empty;

    public override EmulatorRuntimeStatus GetStatus()
    {
        Apple1TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedTapePath = tape.Name is null ? null : _tapePath,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    public override bool PowerOff()
    {
        // Switching off ends a recording, so it reaches the file now rather than waiting in memory.
        _ = TapeControl("stop");
        return base.PowerOff();
    }

    /// <summary>An existing WAV is inserted write protected; a new file name makes a blank, writable tape.</summary>
    public override bool LoadTape(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            _session.InsertTape(filePath, writable: !File.Exists(filePath));
            _tapePath = filePath;
            StatusMessage = Loc.Format("Apple1_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool TapeControl(string action)
    {
        // The recorder has its own power supply, but the screen offers it only while the computer is on.
        if (!IsPoweredOn)
        {
            return false;
        }

        try
        {
            return _session.ControlTape(action);
        }
        catch (InvalidOperationException)
        {
            StatusMessage = Loc.GetString("Apple1_TapeProtected");
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(_tapePath ?? string.Empty);
            return false;
        }
        finally
        {
            OnMachineTick();
        }
    }

    public bool LoadListingFile(string filePath)
    {
        try
        {
            if (new FileInfo(filePath).Length > MaxListingBytes)
            {
                StatusMessage = Loc.GetString("Apple1_ListingTooLong");
                return false;
            }

            return Paste(File.ReadAllText(filePath));
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    protected override string DescribeUnavailableProfile(string profileId) =>
        Loc.Format("Apple1_RomMissingFormat", string.Join(", ", _session.MissingRoms(profileId)));

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        Apple1TapeStatus tape = _session.ReadTapeStatus();
        TapeStatusText = tape.Name is null ? Loc.GetString("Apple1_NoTape") : DescribeTape(tape);
        int pending = _session.PendingInputCount;
        PasteStatusText = pending == 0 ? string.Empty : Loc.Format("Apple1_PastePendingFormat", pending);
        RomNotesText = string.Join(Environment.NewLine,
            Loc.GetString(_session.HasCharacterRom ? "Apple1_FontRom" : "Apple1_FontFallback"),
            Loc.GetString(_session.HasCassetteProm ? "Apple1_PromPresent" : "Apple1_PromMissing"));
    }

    protected override void Dispose(bool disposing)
    {
        // Closing the application must not lose a recording.
        if (disposing)
        {
            _ = TapeControlOnExit();
        }

        base.Dispose(disposing);
    }

    private bool TapeControlOnExit()
    {
        try
        {
            return _session.ControlTape("stop");
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            return false;
        }
    }

    private static bool IsFileFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private static string DescribeTape(Apple1TapeStatus tape) => string.Create(
        CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss}{(tape.IsWritable ? " • RW" : " • RO")}");

    private bool Paste(string text)
    {
        if (!SendText(text))
        {
            StatusMessage = Loc.GetString("Apple1_ListingTooLong");
            return false;
        }

        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private void PasteListing()
    {
        if (_clipboard is not null && _clipboard.ContainsText() && _clipboard.GetText() is { Length: > 0 } text)
        {
            _ = Paste(text);
        }
    }

    [RelayCommand]
    private void OpenListing()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple1_ListingFilter") };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadListingFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void CancelPaste()
    {
        _session.CancelPaste();
        OnMachineTick();
    }

    [RelayCommand]
    private void ClearScreen()
    {
        if (SendText("\f"))
        {
            Present();
        }
    }

    [RelayCommand]
    private void InsertTape()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple1_TapeFilter") };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Filter = Loc.GetString("Apple1_TapeFilter"), OverwritePrompt = false, FileName = "apple1-tape.wav" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (File.Exists(dialog.FileName))
        {
            StatusMessage = Loc.GetString("Apple1_TapeExists");
            return;
        }

        _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);
}
