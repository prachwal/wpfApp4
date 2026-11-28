using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Live MOS 6502 CPU &amp; 64 KB RAM debugger ViewModel
/// (registers PC/A/X/Y/SP/P, disassembler, breakpoints, hex memory inspector).
/// </summary>
public sealed partial class Mos6502DebuggerViewModel : ObservableObject
{
    private readonly Func<bool> _isAvailable;
    private readonly Func<IReadOnlyList<CpuRegisterSnapshot>> _readRegisters;
    private readonly Func<ushort, int, byte[]> _readMemory;
    private readonly Func<ushort, int, string> _disassembleAt;
    private readonly Action _stepInstruction;
    private readonly Action _stepFrame;
    private readonly Func<ushort, bool> _toggleBreakpoint;
    private readonly Action _clearBreakpoints;
    private readonly Func<IReadOnlyList<ushort>> _getBreakpoints;
    private readonly ushort _defaultMemoryAddress;
    private readonly Func<IReadOnlyList<CpuRegisterSnapshot>, string?>? _formatRegisters;

    public Mos6502DebuggerViewModel(
        string title,
        ILocalizationService localizationService,
        Func<bool> isAvailable,
        Func<IReadOnlyList<CpuRegisterSnapshot>> readRegisters,
        Func<ushort, int, byte[]> readMemory,
        Func<ushort, int, string> disassembleAt,
        Action stepInstruction,
        Action stepFrame,
        Func<ushort, bool> toggleBreakpoint,
        Action clearBreakpoints,
        Func<IReadOnlyList<ushort>> getBreakpoints,
        string defaultMemoryAddressHex = "0400",
        Func<IReadOnlyList<CpuRegisterSnapshot>, string?>? formatRegisters = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(isAvailable);
        ArgumentNullException.ThrowIfNull(readRegisters);
        ArgumentNullException.ThrowIfNull(readMemory);
        ArgumentNullException.ThrowIfNull(disassembleAt);
        ArgumentNullException.ThrowIfNull(stepInstruction);
        ArgumentNullException.ThrowIfNull(stepFrame);
        ArgumentNullException.ThrowIfNull(toggleBreakpoint);
        ArgumentNullException.ThrowIfNull(clearBreakpoints);
        ArgumentNullException.ThrowIfNull(getBreakpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultMemoryAddressHex);

        _formatRegisters = formatRegisters;
        Title = title;
        Loc = localizationService;
        _isAvailable = isAvailable;
        _readRegisters = readRegisters;
        _readMemory = readMemory;
        _disassembleAt = disassembleAt;
        _stepInstruction = stepInstruction;
        _stepFrame = stepFrame;
        _toggleBreakpoint = toggleBreakpoint;
        _clearBreakpoints = clearBreakpoints;
        _getBreakpoints = getBreakpoints;
        _defaultMemoryAddress = ParseHexAddress(defaultMemoryAddressHex, 0x0400);
        MemoryAddressHex = defaultMemoryAddressHex;
    }

    /// <summary>Header of the panel; changes when a profile brings another CPU.</summary>
    [ObservableProperty]
    public partial string Title { get; set; }

    public ILocalizationService Loc { get; }

    [ObservableProperty]
    public partial string RegistersSummary { get; set; } = "PC:$0000  A:$00  X:$00  Y:$00  SP:$FD  P:--------";

    [ObservableProperty]
    public partial string DisassemblyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MemoryAddressHex { get; set; }

    [ObservableProperty]
    public partial string MemoryHexDump { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BreakpointAddressHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BreakpointsSummary { get; set; } = "—";

    public void Refresh()
    {
        if (!_isAvailable())
        {
            return;
        }

        IReadOnlyList<CpuRegisterSnapshot> regs = _readRegisters();
        if (regs.Count == 0)
        {
            return;
        }

        ushort pc = 0;
        byte a = 0, x = 0, y = 0, sp = 0, p = 0;
        foreach (CpuRegisterSnapshot reg in regs)
        {
            switch (reg.Name.ToUpperInvariant())
            {
                case "PC": pc = (ushort)reg.Value; break;
                case "A": a = (byte)reg.Value; break;
                case "X": x = (byte)reg.Value; break;
                case "Y": y = (byte)reg.Value; break;
                case "SP": sp = (byte)reg.Value; break;
                case "P": p = (byte)reg.Value; break;
            }
        }

        string flags = FormatFlags(p);
        RegistersSummary = _formatRegisters?.Invoke(regs) ?? string.Create(
            CultureInfo.InvariantCulture,
            $"PC:${pc:X4}  A:${a:X2}  X:${x:X2}  Y:${y:X2}  SP:${sp:X2}  P:{flags} (${p:X2})");

        DisassemblyText = _disassembleAt(pc, 14);

        ushort memAddr = ParseHexAddress(MemoryAddressHex, _defaultMemoryAddress);
        byte[] mem = _readMemory(memAddr, 128);
        MemoryHexDump = FormatHex(memAddr, mem);

        IReadOnlyList<ushort> bps = _getBreakpoints();
        BreakpointsSummary = bps.Count == 0
            ? "—"
            : string.Join(", ", bps.Select(static addr => string.Create(CultureInfo.InvariantCulture, $"${addr:X4}")));
    }

    [RelayCommand]
    private void StepInstruction()
    {
        _stepInstruction();
        Refresh();
    }

    [RelayCommand]
    private void StepFrame()
    {
        _stepFrame();
        Refresh();
    }

    [RelayCommand]
    private void RefreshInspector() => Refresh();

    [RelayCommand]
    private void ToggleBreakpoint()
    {
        if (TryParseHexAddress(BreakpointAddressHex, out ushort addr))
        {
            _ = _toggleBreakpoint(addr);
            Refresh();
        }
    }

    [RelayCommand]
    private void ClearBreakpoints()
    {
        _clearBreakpoints();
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
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string cleaned = text.Trim().TrimStart('$');
        if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[2..];
        }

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
