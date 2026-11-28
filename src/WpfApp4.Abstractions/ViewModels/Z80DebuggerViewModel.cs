using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>
/// Reusable live Zilog Z80 CPU &amp; 64 KB RAM Debugger ViewModel (registers, disassembler, breakpoints, hex inspector).
/// </summary>
public sealed partial class Z80DebuggerViewModel : ObservableObject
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

    public Z80DebuggerViewModel(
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
        string defaultMemoryAddressHex = "4000")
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
        _defaultMemoryAddress = ParseHexAddress(defaultMemoryAddressHex, 0x4000);
        MemoryAddressHex = defaultMemoryAddressHex;
    }

    [ObservableProperty]
    public partial string Title { get; set; }

    public ILocalizationService Loc { get; }

    [ObservableProperty]
    public partial string RegistersSummary { get; set; } =
        "PC:$0000  SP:$FFFF  AF:$0000  BC:$0000  DE:$0000  HL:$0000  F:--------\n" +
        "IX:$0000  IY:$0000  AF':$0000  BC':$0000  DE':$0000  HL':$0000  I:$00 R:$00 IM:0 IFF:0/0";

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
        Z80RegisterValues values = ParseRegisters(regs);
        RegistersSummary = FormatRegistersSummary(values);

        DisassemblyText = _disassembleAt(values.Pc, 14);

        ushort memAddr = ParseHexAddress(MemoryAddressHex, _defaultMemoryAddress);
        byte[] mem = _readMemory(memAddr, 128);
        MemoryHexDump = FormatHex(memAddr, mem);

        IReadOnlyList<ushort> bps = _getBreakpoints();
        BreakpointsSummary = bps.Count == 0
            ? "—"
            : string.Join(", ", bps.Select(static a => string.Create(CultureInfo.InvariantCulture, $"${a:X4}")));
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
            _toggleBreakpoint(addr);
            Refresh();
        }
    }

    [RelayCommand]
    private void ClearBreakpoints()
    {
        _clearBreakpoints();
        Refresh();
    }

    private static Z80RegisterValues ParseRegisters(IReadOnlyList<CpuRegisterSnapshot> regs)
    {
        ushort pc = 0;
        ushort sp = 0;
        ushort ix = 0;
        ushort iy = 0;
        ushort af = 0;
        ushort bc = 0;
        ushort de = 0;
        ushort hl = 0;
        ushort afAlt = 0;
        ushort bcAlt = 0;
        ushort deAlt = 0;
        ushort hlAlt = 0;
        byte a = 0, f = 0, b = 0, c = 0, d = 0, e = 0, h = 0, l = 0;
        byte aAlt = 0, fAlt = 0, bAlt = 0, cAlt = 0, dAlt = 0, eAlt = 0, hAlt = 0, lAlt = 0;
        byte i = 0, r = 0, im = 0, iff1 = 0, iff2 = 0;
        bool hasAf = false, hasBc = false, hasDe = false, hasHl = false;
        bool hasAfAlt = false, hasBcAlt = false, hasDeAlt = false, hasHlAlt = false;
        bool hasF = false;

        foreach (CpuRegisterSnapshot reg in regs)
        {
            switch (reg.Name.ToUpperInvariant())
            {
                case "PC": pc = (ushort)reg.Value; break;
                case "SP": sp = (ushort)reg.Value; break;
                case "IX": ix = (ushort)reg.Value; break;
                case "IY": iy = (ushort)reg.Value; break;
                case "AF": af = (ushort)reg.Value; hasAf = true; break;
                case "BC": bc = (ushort)reg.Value; hasBc = true; break;
                case "DE": de = (ushort)reg.Value; hasDe = true; break;
                case "HL": hl = (ushort)reg.Value; hasHl = true; break;
                case "AF'": afAlt = (ushort)reg.Value; hasAfAlt = true; break;
                case "BC'": bcAlt = (ushort)reg.Value; hasBcAlt = true; break;
                case "DE'": deAlt = (ushort)reg.Value; hasDeAlt = true; break;
                case "HL'": hlAlt = (ushort)reg.Value; hasHlAlt = true; break;
                case "A": a = (byte)reg.Value; break;
                case "F": f = (byte)reg.Value; hasF = true; break;
                case "B": b = (byte)reg.Value; break;
                case "C": c = (byte)reg.Value; break;
                case "D": d = (byte)reg.Value; break;
                case "E": e = (byte)reg.Value; break;
                case "H": h = (byte)reg.Value; break;
                case "L": l = (byte)reg.Value; break;
                case "A'": aAlt = (byte)reg.Value; break;
                case "F'": fAlt = (byte)reg.Value; break;
                case "B'": bAlt = (byte)reg.Value; break;
                case "C'": cAlt = (byte)reg.Value; break;
                case "D'": dAlt = (byte)reg.Value; break;
                case "E'": eAlt = (byte)reg.Value; break;
                case "H'": hAlt = (byte)reg.Value; break;
                case "L'": lAlt = (byte)reg.Value; break;
                case "I": i = (byte)reg.Value; break;
                case "R": r = (byte)reg.Value; break;
                case "IM": im = (byte)reg.Value; break;
                case "IFF1": iff1 = reg.Value != 0 ? (byte)1 : (byte)0; break;
                case "IFF2": iff2 = reg.Value != 0 ? (byte)1 : (byte)0; break;
            }
        }

        if (!hasAf) af = (ushort)((a << 8) | f);
        else if (!hasF) f = (byte)(af & 0xFF);

        if (!hasBc) bc = (ushort)((b << 8) | c);
        if (!hasDe) de = (ushort)((d << 8) | e);
        if (!hasHl) hl = (ushort)((h << 8) | l);
        if (!hasAfAlt) afAlt = (ushort)((aAlt << 8) | fAlt);
        if (!hasBcAlt) bcAlt = (ushort)((bAlt << 8) | cAlt);
        if (!hasDeAlt) deAlt = (ushort)((dAlt << 8) | eAlt);
        if (!hasHlAlt) hlAlt = (ushort)((hAlt << 8) | lAlt);

        return new Z80RegisterValues(pc, sp, af, bc, de, hl, f, ix, iy, afAlt, bcAlt, deAlt, hlAlt, i, r, im, iff1, iff2);
    }

    private static string FormatRegistersSummary(Z80RegisterValues v)
    {
        string flags = FormatFlags(v.F);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"PC:${v.Pc:X4}  SP:${v.Sp:X4}  AF:${v.Af:X4}  BC:${v.Bc:X4}  DE:${v.De:X4}  HL:${v.Hl:X4}  F:{flags}\n" +
            $"IX:${v.Ix:X4}  IY:${v.Iy:X4}  AF':${v.AfAlt:X4}  BC':${v.BcAlt:X4}  DE':${v.DeAlt:X4}  HL':${v.HlAlt:X4}  I:${v.I:X2} R:${v.R:X2} IM:{v.Im} IFF:{v.Iff1}/{v.Iff2}");
    }

    private static string FormatFlags(byte f) =>
        new(
        [
            (f & 0x80) != 0 ? 'S' : '-',
            (f & 0x40) != 0 ? 'Z' : '-',
            '-',
            (f & 0x10) != 0 ? 'H' : '-',
            '-',
            (f & 0x04) != 0 ? 'P' : '-',
            (f & 0x02) != 0 ? 'N' : '-',
            (f & 0x01) != 0 ? 'C' : '-',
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

    private readonly record struct Z80RegisterValues(
        ushort Pc,
        ushort Sp,
        ushort Af,
        ushort Bc,
        ushort De,
        ushort Hl,
        byte F,
        ushort Ix,
        ushort Iy,
        ushort AfAlt,
        ushort BcAlt,
        ushort DeAlt,
        ushort HlAlt,
        byte I,
        byte R,
        byte Im,
        byte Iff1,
        byte Iff2);
}
