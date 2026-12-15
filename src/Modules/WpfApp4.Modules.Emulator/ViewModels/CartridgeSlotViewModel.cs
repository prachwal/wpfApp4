using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Emulator;

/// <summary>
/// MVVM ViewModel for the Commodore 64 Expansion Port (Cartridge Slot) control panel.
/// </summary>
public sealed partial class CartridgeSlotViewModel : ObservableObject
{
    private readonly C64EmulatorSession _session;

    public CartridgeSlotViewModel(C64EmulatorSession session, ILocalizationService localizationService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        Loc = localizationService;
        RefreshState();
    }

    public ILocalizationService Loc { get; }

    /// <summary>Raised after a game cartridge is inserted, from the panel or a command; the insert can change the serial interface.</summary>
    public event EventHandler<bool>? CartridgeInserted;

    [ObservableProperty]
    public partial bool HasCartridge { get; set; }

    [ObservableProperty]
    public partial string CartridgeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CartridgeInfoText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ExromActive { get; set; }

    [ObservableProperty]
    public partial bool GameActive { get; set; }

    [ObservableProperty]
    public partial bool LedOn { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public void RefreshState()
    {
        // A SwiftLink or Turbo232 is the serial interface, not a game cartridge, and an REU has its own catalog entry, so the slot stays empty for them.
        (bool hasCart, string? name, int hwType, int sizeKb, bool exrom, bool game, bool led) = _session.WithExpansionPort(port =>
            port?.Cartridge is { } c and not (SwiftLinkCartridge or RrNetCartridge or ReuCartridge)
                ? (true, c.Name, c.HardwareType, c.SizeKb, c.Exrom, c.Game, c.Led)
                : (false, (string?)null, 0, 0, false, false, false));

        HasCartridge = hasCart;
        CartridgeName = hasCart && !string.IsNullOrWhiteSpace(name) ? name : Loc.GetString("Emulator_NoCartridge");
        CartridgeInfoText = hasCart
            ? string.Create(CultureInfo.InvariantCulture, $"{CrtFile.TypeName(hwType)} • {sizeKb} KB")
            : Loc.GetString("Emulator_ExpansionPortIdle");
        ExromActive = exrom;
        GameActive = game;
        LedOn = led;
    }

    public bool LoadCartridgeFromPath(string path)
    {
        try
        {
            ErrorMessage = null;
            IC64Cartridge cart = CrtFile.Load(path);
            _session.EnsureInitialized();
            bool inserted = _session.WithExpansionPort(port =>
            {
                if (port is null || port.Cartridge is RrNetCartridge or ReuCartridge) return false;
                port.Insert(cart);
                return true;
            });
            if (!inserted)
            {
                ErrorMessage = Loc.GetString(_session.ReuSizeKb is null ? "Emulator_RrNetRemoveFirst" : "Emulator_ExpansionPortBusy");
                return false;
            }
            bool replacedSerialInterface = _session.GameCartridgeInserted();
            RefreshState();
            CartridgeInserted?.Invoke(this, replacedSerialInterface);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void DropCartridge(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) LoadCartridgeFromPath(path);
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Emulator_CartridgeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            Filter = "C64 Cartridges (*.crt;*.bin)|*.crt;*.bin|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            LoadCartridgeFromPath(dialog.FileName);
        }
    }

    [RelayCommand]
    private void Freeze()
    {
        ErrorMessage = null;
        _session.WithExpansionPort(port => port.PressFreeze());
        RefreshState();
    }

    [RelayCommand]
    private void ResetCartridge()
    {
        ErrorMessage = null;
        _session.WithExpansionPort(port => port.PressReset());
        RefreshState();
    }

    [RelayCommand]
    private void Eject()
    {
        ErrorMessage = null;
        // Ejecting here must not pull out a SwiftLink: the serial interface would then point at a dead ACIA.
        _session.WithExpansionPort(port =>
        {
            if (port.Cartridge is not (SwiftLinkCartridge or RrNetCartridge))
            {
                port.Eject();
            }
        });
        RefreshState();
    }
}
