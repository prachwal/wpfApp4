using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Console68000;
using WpfApp4.Modules.Console68000.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Console 68000 screen: the shared raster machine screen plus raw program loading.</summary>
public sealed partial class Console68000ViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorProgramController, IEmulatorPortsController
{
    private readonly Console68000EmulatorSession _session;

    public Console68000ViewModel(
        Console68000EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, userSettingsService, localizationService, "console68000", "Nav_Console68000", "001000", fullscreenService)
    {
        _session = session;
    }

    public override string StateFileExtension => ".c68state";

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial-terminal", "Serial Terminal", MachinePortKind.Serial, MachinePortGroup.TerminalAscii, "DUART 68681 / MMIO Console Terminal")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots => [];

    public override string InputLabel => Loc.GetString("Console68000_InputLabel");

    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");

    [ObservableProperty]
    public partial string LoadAddressHex { get; set; } = "001000";

    [ObservableProperty]
    public partial string StartAddressHex { get; set; } = string.Empty;

    public string? ProgramError { get; private set; }

    bool IEmulatorProgramController.LoadProgram(string filePath, ushort loadAddress, ushort? startAddress) =>
        LoadProgram(filePath, (uint)loadAddress, startAddress);

    public bool LoadProgram(string filePath, uint loadAddress, uint? startAddress = null)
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
            if (length is < 1 or > Console68000Machine.RamLength)
            {
                return FailProgram(Loc.GetString("Console68000_ProgramDoesNotFit"));
            }

            _session.LoadProgram(File.ReadAllBytes(filePath), loadAddress, startAddress);
            StatusMessage = Loc.Format("Console68000_ProgramLoadedFormat", Path.GetFileName(filePath), loadAddress.ToString("X6", CultureInfo.InvariantCulture));
            Present();
            return true;
        }
        catch (ArgumentException)
        {
            return FailProgram(Loc.GetString("Console68000_ProgramDoesNotFit"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return FailProgram(Loc.Format("Emulator_FileErrorFormat", Path.GetFileName(filePath)));
        }
    }

    [RelayCommand]
    private void LoadProgramFile()
    {
        if (!TryParseAddress(LoadAddressHex, out uint load)
            || (!string.IsNullOrWhiteSpace(StartAddressHex) && !TryParseAddress(StartAddressHex, out _)))
        {
            StatusMessage = Loc.GetString("Console68000_BadAddress");
            return;
        }

        uint? start = TryParseAddress(StartAddressHex, out uint parsed) ? parsed : null;
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Console68000_ProgramFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadProgram(dialog.FileName, load, start);
        }
    }

    internal static bool TryParseAddress(string text, out uint address) =>
        uint.TryParse(text.AsSpan().Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)
        && address <= 0x00FF_FFFF;

    private bool FailProgram(string message)
    {
        ProgramError = message;
        StatusMessage = message;
        return false;
    }
}
