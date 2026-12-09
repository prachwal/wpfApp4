using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Live CPU debugger with a MOS 6502 register display by default.
/// </summary>
public sealed partial class Mos6502DebuggerViewModel : ObservableObject
{
    private readonly Func<bool> _isAvailable;
    private readonly Func<IReadOnlyList<CpuRegisterSnapshot>> _readRegisters;
    private readonly Func<uint, int, byte[]> _readMemory;
    private readonly Func<uint, int, string> _disassembleAt;
    private readonly Action _stepInstruction;
    private readonly Action _stepFrame;
    private readonly Func<uint, bool> _toggleBreakpoint;
    private readonly Action _clearBreakpoints;
    private readonly Func<IReadOnlyList<uint>> _getBreakpoints;
    private readonly uint _defaultMemoryAddress;
    private readonly uint _maximumAddress;
    private readonly string _addressFormat;
    private readonly Func<IReadOnlyList<CpuRegisterSnapshot>, string?>? _formatRegisters;

    public Mos6502DebuggerViewModel(
        string title,
        ILocalizationService localizationService,
        Func<bool> isAvailable,
        Func<IReadOnlyList<CpuRegisterSnapshot>> readRegisters,
        Func<uint, int, byte[]> readMemory,
        Func<uint, int, string> disassembleAt,
        Action stepInstruction,
        Action stepFrame,
        Func<uint, bool> toggleBreakpoint,
        Action clearBreakpoints,
        Func<IReadOnlyList<uint>> getBreakpoints,
        string defaultMemoryAddressHex = "0400",
        Func<IReadOnlyList<CpuRegisterSnapshot>, string?>? formatRegisters = null,
        uint maximumAddress = ushort.MaxValue)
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
        _maximumAddress = maximumAddress;
        _addressFormat = maximumAddress > ushort.MaxValue ? "X6" : "X4";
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

        uint pc = 0;
        byte a = 0, x = 0, y = 0, sp = 0, p = 0;
        foreach (CpuRegisterSnapshot reg in regs)
        {
            switch (reg.Name.ToUpperInvariant())
            {
                case "PC": pc = reg.Value & _maximumAddress; break;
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

        uint memAddr = ParseHexAddress(MemoryAddressHex, _defaultMemoryAddress);
        byte[] mem = _readMemory(memAddr, 128);
        MemoryHexDump = FormatHex(memAddr, mem);

        IReadOnlyList<uint> bps = _getBreakpoints();
        BreakpointsSummary = bps.Count == 0
            ? "—"
            : string.Join(", ", bps.Select(addr => "$" + addr.ToString(_addressFormat, CultureInfo.InvariantCulture)));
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
        if (TryParseHexAddress(BreakpointAddressHex, out uint addr))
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

    private uint ParseHexAddress(string? text, uint fallback) =>
        TryParseHexAddress(text, out uint addr) ? addr : fallback;

    private bool TryParseHexAddress(string? text, out uint addr)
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

        return uint.TryParse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out addr) &&
            addr <= _maximumAddress;
    }

    private string FormatHex(uint baseAddr, byte[] data)
    {
        StringBuilder sb = new(data.Length * 4);
        for (int offset = 0; offset < data.Length; offset += 16)
        {
            uint lineAddr = (baseAddr + (uint)offset) & _maximumAddress;
            sb.Append('$').Append(lineAddr.ToString(_addressFormat, CultureInfo.InvariantCulture)).Append(": ");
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
