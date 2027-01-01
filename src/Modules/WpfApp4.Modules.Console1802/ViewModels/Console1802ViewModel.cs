using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Console1802;
using WpfApp4.Modules.Console1802.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>CDP1802 Console screen: the shared raster machine screen plus raw program loading.</summary>
public sealed partial class Console1802ViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorProgramController, IEmulatorPortsController
{
    private readonly Console1802EmulatorSession _session;

    public Console1802ViewModel(
        Console1802EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, userSettingsService, localizationService, "console1802", "Nav_Console1802", "0000", fullscreenService)
    {
        _session = session;
    }

    public override string StateFileExtension => ".c18state";

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial-terminal", "Serial Terminal", MachinePortKind.Serial, MachinePortGroup.TerminalAscii, "CDP1802 Q/EF Bit-bang Serial Terminal")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots => [];

    protected override IMachineDebugSession? DebugSession => _session;

    public override string InputLabel => Loc.GetString("Console1802_InputLabel");

    [ObservableProperty]
    public partial string LoadAddressHex { get; set; } = "0000";

    [ObservableProperty]
    public partial string StartAddressHex { get; set; } = string.Empty;

    public string? ProgramError { get; private set; }

    public bool LoadProgram(string filePath, ushort loadAddress, ushort? startAddress = null)
    {
        ProgramError = null;
        if (!IsPoweredOn)
        {
            return FailProgram(Loc.GetString("Machine_PoweredOffBanner"));
        }

        try
        {
            // The file cannot be larger than RAM; check before reading it into memory.
            long length = new FileInfo(filePath).Length;
            if (length is < 1 or > Console1802Machine.RamLength)
            {
                return FailProgram(Loc.GetString("Console1802_ProgramDoesNotFit"));
            }

            _session.LoadProgram(File.ReadAllBytes(filePath), loadAddress, startAddress);
            StatusMessage = Loc.Format("Console1802_ProgramLoadedFormat", Path.GetFileName(filePath), loadAddress.ToString("X4", CultureInfo.InvariantCulture));
            Present();
            return true;
        }
        catch (ArgumentException)
        {
            return FailProgram(Loc.GetString("Console1802_ProgramDoesNotFit"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return FailProgram(Loc.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath)));
        }
    }

    [RelayCommand]
    private void LoadProgramFile()
    {
        if (!TryParseAddress(LoadAddressHex, out ushort load)
            || (!string.IsNullOrWhiteSpace(StartAddressHex) && !TryParseAddress(StartAddressHex, out _)))
        {
            StatusMessage = Loc.GetString("Console1802_BadAddress");
            return;
        }

        ushort? start = TryParseAddress(StartAddressHex, out ushort parsed) ? parsed : null;
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Console1802_ProgramFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadProgram(dialog.FileName, load, start);
        }
    }

    internal static bool TryParseAddress(string text, out ushort address) =>
        ushort.TryParse(text.AsSpan().Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);

    private bool FailProgram(string message)
    {
        ProgramError = message;
        StatusMessage = message;
        return false;
    }
}
