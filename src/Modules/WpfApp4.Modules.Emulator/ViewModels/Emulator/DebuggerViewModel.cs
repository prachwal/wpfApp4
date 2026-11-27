using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Emulator;

/// <summary>
/// Live MOS 6502/6510 CPU &amp; 64 KB RAM Debugger ViewModel (registers, disassembler, breakpoints, hex inspector).
/// </summary>
public sealed partial class DebuggerViewModel : ObservableObject
{
    private readonly C64EmulatorSession _session;
    private readonly ILocalizationService _localizationService;
    private readonly Action _onMachineStepped;

    public DebuggerViewModel(C64EmulatorSession session, ILocalizationService localizationService, Action onMachineStepped)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(onMachineStepped);

        _session = session;
        _localizationService = localizationService;
        _onMachineStepped = onMachineStepped;
    }

    public ILocalizationService Loc => _localizationService;

    [ObservableProperty]
    public partial string RegistersSummary { get; set; } = "PC:$0000  A:$00  X:$00  Y:$00  SP:$FF  P:--------";

    [ObservableProperty]
    public partial string DisassemblyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MemoryAddressHex { get; set; } = "0400";

    [ObservableProperty]
    public partial string MemoryHexDump { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BreakpointAddressHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BreakpointsSummary { get; set; } = "—";

    public void Refresh()
    {
        if (!_session.IsInitialized)
        {
            return;
        }

        C64CpuRegisters regs = _session.ReadCpuRegisters();
        string flags = FormatFlags(regs.P);
        RegistersSummary = string.Create(
            CultureInfo.InvariantCulture,
            $"PC:${regs.Pc:X4}  A:${regs.A:X2}  X:${regs.X:X2}  Y:${regs.Y:X2}  SP:${regs.Sp:X2}  P:{flags} (${regs.P:X2})  Cyc:{regs.TotalCycles:N0}");

        DisassemblyText = _session.DisassembleAt(regs.Pc, instructionCount: 14);

        ushort memAddr = ParseHexAddress(MemoryAddressHex, 0x0400);
        byte[] mem = _session.ReadMemory(memAddr, 128);
        MemoryHexDump = FormatHex(memAddr, mem);

        IReadOnlyList<ushort> bps = _session.GetBreakpoints();
        BreakpointsSummary = bps.Count == 0
            ? "—"
            : string.Join(", ", bps.Select(static a => string.Create(CultureInfo.InvariantCulture, $"${a:X4}")));
    }

    [RelayCommand]
    private void StepInstruction()
    {
        _session.StepInstruction();
        _onMachineStepped();
        Refresh();
    }

    [RelayCommand]
    private void StepFrame()
    {
        _session.StepAndPublishFrame();
        _onMachineStepped();
        Refresh();
    }

    [RelayCommand]
    private void RefreshInspector() => Refresh();

    [RelayCommand]
    private void ToggleBreakpoint()
    {
        if (TryParseHexAddress(BreakpointAddressHex, out ushort addr))
        {
            _session.ToggleBreakpoint(addr);
            Refresh();
        }
    }

    [RelayCommand]
    private void ClearBreakpoints()
    {
        _session.ClearBreakpoints();
        Refresh();
    }

    private static string FormatFlags(byte p) =>
        new(
        [
            (p & 0x80) != 0 ? 'N' : '-',
            (p & 0x40) != 0 ? 'V' : '-',
            '-',
            (p & 0x10) != 0 ? 'B' : '-',
            (p & 0x08) != 0 ? 'D' : '-',
            (p & 0x04) != 0 ? 'I' : '-',
            (p & 0x02) != 0 ? 'Z' : '-',
            (p & 0x01) != 0 ? 'C' : '-',
        ]);

    private static ushort ParseHexAddress(string? text, ushort fallback) =>
        TryParseHexAddress(text, out ushort addr) ? addr : fallback;

    private static bool TryParseHexAddress(string? text, out ushort addr)
    {
        addr = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string cleaned = text.Trim().TrimStart('$');
        if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) cleaned = cleaned[2..];
        return ushort.TryParse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out addr);
    }

    private static string FormatHex(ushort baseAddr, byte[] data)
    {
        StringBuilder sb = new(data.Length * 4);
        for (int offset = 0; offset < data.Length; offset += 16)
        {
            ushort lineAddr = unchecked((ushort)(baseAddr + offset));
            sb.Append(CultureInfo.InvariantCulture, $"${lineAddr:X4}: ");
            int count = Math.Min(16, data.Length - offset);
            for (int i = 0; i < count; i++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{data[offset + i]:X2} ");
            }

            sb.Append(" |");
            for (int i = 0; i < count; i++)
            {
                byte b = data[offset + i];
                sb.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
            }

            sb.AppendLine("|");
        }

        return sb.ToString();
    }
}
