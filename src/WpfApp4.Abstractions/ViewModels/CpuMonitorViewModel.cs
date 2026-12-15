using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>A single register cell of the CPU monitor: name, bit width and the editable hex text.</summary>
public sealed partial class RegisterCellViewModel : ObservableObject
{
    public RegisterCellViewModel(string name, int bits)
    {
        Name = name;
        Bits = bits;
    }

    public string Name { get; }

    public int Bits { get; }

    [ObservableProperty]
    public partial string Text { get; set; } = "—";
}

/// <summary>A single flag toggle of the CPU monitor.</summary>
public sealed partial class MonitorFlagViewModel : ObservableObject
{
    public MonitorFlagViewModel(CpuMonitorFlag flag, bool isSet)
    {
        Flag = flag;
        IsSet = isSet;
    }

    public CpuMonitorFlag Flag { get; }

    [ObservableProperty]
    public partial bool IsSet { get; set; }
}

/// <summary>
/// Generic CPU monitor view model: renders registers and flags from a <see cref="CpuMonitorDefinition"/>,
/// shows disassembly and a memory inspector with optional writes, and controls stepping and breakpoints.
/// </summary>
public sealed partial class CpuMonitorViewModel : ObservableObject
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
    private readonly Func<CpuMonitorDefinition?> _monitorDefinition;
    private readonly uint _maximumAddress;
    private readonly IMachineDebugTargetSession? _debugTargetSession;
    private readonly uint _defaultMemoryAddress;
    private readonly Func<bool>? _isRunning;
    private readonly Action? _toggleRunPause;
    private readonly Func<bool>? _canWriteMemory;
    private readonly Action<uint, byte[]>? _writeMemory;
    private readonly Func<bool>? _canWriteRegisters;
    private readonly Action<string, long>? _setRegister;
    private readonly Func<bool>? _canRunTo;
    private readonly Func<uint, bool>? _runTo;

    public CpuMonitorViewModel(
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
        Func<CpuMonitorDefinition?> monitorDefinition,
        uint maximumAddress,
        string defaultMemoryAddressHex = "0000",
        Func<bool>? isRunning = null,
        Action? toggleRunPause = null,
        Func<bool>? canWriteMemory = null,
        Action<uint, byte[]>? writeMemory = null,
        Func<bool>? canWriteRegisters = null,
        Action<string, long>? setRegister = null,
        Func<bool>? canRunTo = null,
        Func<uint, bool>? runTo = null,
        IMachineDebugTargetSession? debugTargetSession = null,
        bool hasStepFrame = true)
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
        ArgumentNullException.ThrowIfNull(monitorDefinition);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultMemoryAddressHex);

        Title = title;
        Loc = localizationService;
        _isAvailable = isAvailable;
        _readRegisters = readRegisters;
        _readMemory = readMemory;
        _disassembleAt = disassembleAt;
        _stepInstruction = stepInstruction;
        _stepFrame = stepFrame;
        HasStepFrame = hasStepFrame;
        _toggleBreakpoint = toggleBreakpoint;
        _clearBreakpoints = clearBreakpoints;
        _getBreakpoints = getBreakpoints;
        _monitorDefinition = monitorDefinition;
        _maximumAddress = maximumAddress;
        _debugTargetSession = debugTargetSession is { DebugTargets.Count: > 1 } ? debugTargetSession : null;
        _isRunning = isRunning;
        _toggleRunPause = toggleRunPause;
        _canWriteMemory = canWriteMemory;
        _writeMemory = canWriteMemory is null ? null : writeMemory;
        _canWriteRegisters = canWriteRegisters;
        _setRegister = canWriteRegisters is null ? null : setRegister;
        _canRunTo = canRunTo;
        _runTo = canRunTo is null ? null : runTo;
        _defaultMemoryAddress = ParseHexAddress(defaultMemoryAddressHex, 0);
        MemoryAddressHex = defaultMemoryAddressHex;
        CanWriteMemory = false;
        CanWriteRegisters = false;
        CanRunTo = false;
        HasRunControl = toggleRunPause is not null;
        DebugTargets = _debugTargetSession?.DebugTargets ?? [];
        Flags = [];
        Groups = [];
        SelectedDebugTargetId = _debugTargetSession?.SelectedDebugTargetId ?? string.Empty;
    }

    public ILocalizationService Loc { get; }

    public IReadOnlyList<MachineDebugTarget> DebugTargets { get; }

    public bool HasDebugTargetSelector => DebugTargets.Count > 1;

    [ObservableProperty]
    public partial string SelectedDebugTargetId { get; set; }

    partial void OnSelectedDebugTargetIdChanged(string value)
    {
        if (_debugTargetSession?.SelectDebugTarget(value) == true)
        {
            MemoryAddressHex = _debugTargetSession.SelectedMaximumDebugAddress <= 0xFFFF ? "0000" : "000000";
            BreakpointAddressHex = _debugTargetSession.SelectedMaximumDebugAddress <= 0xFFFF ? "0000" : "000000";
            Refresh();
        }
    }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial bool CanWriteMemory { get; set; }

    [ObservableProperty]
    public partial bool IsMemoryReadOnly { get; set; }

    [ObservableProperty]
    public partial bool HasFlags { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRegisterReadOnly))]
    public partial bool CanWriteRegisters { get; set; }

    public bool IsRegisterReadOnly => !CanWriteRegisters;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompactLayout))]
    public partial bool IsWideLayout { get; set; }

    public bool IsCompactLayout => !IsWideLayout;

    [ObservableProperty]
    public partial bool CanRunTo { get; set; }

    [ObservableProperty]
    public partial bool HasRunControl { get; set; }

    public bool HasStepFrame { get; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string RunPauseLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DisassemblyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MemoryAddressHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MemoryHexDump { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BreakpointAddressHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BreakpointsSummary { get; set; } = "—";

    public System.Collections.ObjectModel.ObservableCollection<MonitorGroupViewModel> Groups { get; }

    public System.Collections.ObjectModel.ObservableCollection<MonitorFlagViewModel> Flags { get; }

    /// <summary>A register group rendered when the session provides no definition; grouped register snapshots.</summary>
    public sealed partial class MonitorGroupViewModel : ObservableObject
    {
        public MonitorGroupViewModel(string title, IReadOnlyList<RegisterCellViewModel> cells)
        {
            Title = title;
            Cells = cells;
        }

        public string Title { get; }

        public IReadOnlyList<RegisterCellViewModel> Cells { get; }
    }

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

        RenderGroups(regs);
        RenderFlags(regs);
        UpdateRunState();
        CanWriteMemory = _canWriteMemory?.Invoke() ?? false;
        IsMemoryReadOnly = !CanWriteMemory;
        CanWriteRegisters = _canWriteRegisters?.Invoke() ?? false;
        CanRunTo = _canRunTo?.Invoke() ?? false;

        uint pc = FindRegisterValue(regs, "PC") ?? 0;
        uint maximumAddress = _debugTargetSession?.SelectedMaximumDebugAddress ?? _maximumAddress;
        pc &= maximumAddress;
        DisassemblyText = _disassembleAt(pc, 14);

        uint memAddr = ParseHexAddress(MemoryAddressHex, _defaultMemoryAddress);
        byte[] mem = _readMemory(memAddr, 128);
        MemoryHexDump = FormatHex(memAddr, mem);

        IReadOnlyList<uint> bps = _getBreakpoints();
        string breakpointFormat = maximumAddress > 0xFFFF ? "X8" : "X4";
        BreakpointsSummary = bps.Count == 0
            ? "—"
            : string.Join(", ", bps.Select(a => string.Create(CultureInfo.InvariantCulture, $"${a.ToString(breakpointFormat, CultureInfo.InvariantCulture)}")));
    }

    private void RenderGroups(IReadOnlyList<CpuRegisterSnapshot> regs)
    {
        CpuMonitorDefinition? definition = _monitorDefinition();
        IReadOnlyList<CpuMonitorGroup> groups = definition?.Groups
            ?? [new CpuMonitorGroup("Registers", [.. regs.Select(static r => new CpuMonitorRegister(r.Name, r.BitWidth))])];

        if (Groups.Count != groups.Count || Groups.Where((group, index) =>
            group.Title != groups[index].Title ||
            !group.Cells.Select(cell => cell.Name).SequenceEqual(groups[index].Registers.Select(register => register.Name))).Any())
        {
            Groups.Clear();
            foreach (CpuMonitorGroup group in groups)
            {
                List<RegisterCellViewModel> cells = [];
                foreach (CpuMonitorRegister register in group.Registers)
                {
                    cells.Add(new RegisterCellViewModel(register.Name, register.Bits));
                }

                Groups.Add(new MonitorGroupViewModel(group.Title, cells));
            }
        }

        foreach (MonitorGroupViewModel group in Groups)
        {
            foreach (RegisterCellViewModel cell in group.Cells)
            {
                uint? value = FindRegisterValue(regs, cell.Name);
                int digits = Math.Max(1, cell.Bits / 4);
                cell.Text = value is null
                    ? "—"
                    : string.Create(CultureInfo.InvariantCulture, $"${(value.Value & ((1L << cell.Bits) - 1)).ToString($"X{digits}", CultureInfo.InvariantCulture)}");
            }
        }
    }

    private void RenderFlags(IReadOnlyList<CpuRegisterSnapshot> regs)
    {
        CpuMonitorDefinition? definition = _monitorDefinition();
        IReadOnlyList<CpuMonitorFlag> flags = definition?.Flags ?? [];
        if (flags.Count == 0)
        {
            if (Flags.Count > 0)
            {
                Flags.Clear();
                HasFlags = false;
            }

            return;
        }

        HasFlags = true;

        string flagsRegister = definition!.FlagsRegister ?? "F";
        uint? pairValue = definition.FlagsPairRegister is string pair ? FindRegisterValue(regs, pair) : null;
        uint flagValue = FindRegisterValue(regs, flagsRegister) ?? ((pairValue ?? 0) & 0xFF);

        if (Flags.Count != flags.Count || Flags.Where((flag, index) => flag.Flag != flags[index]).Any())
        {
            Flags.Clear();
            foreach (CpuMonitorFlag flag in flags)
            {
                Flags.Add(new MonitorFlagViewModel(flag, (flagValue & (1 << flag.Bit)) != 0));
            }
        }
        else
        {
            foreach (MonitorFlagViewModel vm in Flags)
            {
                vm.IsSet = (flagValue & (1 << vm.Flag.Bit)) != 0;
            }
        }

        _flagsValue = flagValue;
        _flagsPairValue = pairValue ?? 0;
        _flagsRegister = definition.FlagsRegister;
        _flagsPairRegister = definition.FlagsPairRegister;
    }

    private uint _flagsValue;
    private uint _flagsPairValue;
    private string? _flagsRegister;
    private string? _flagsPairRegister;

    private void UpdateRunState()
    {
        IsRunning = _isRunning?.Invoke() ?? false;
        RunPauseLabel = IsRunning
            ? Loc.GetString("Monitor_Pause")
            : Loc.GetString("Monitor_Run");
    }

    [RelayCommand]
    private void RunPause()
    {
        _toggleRunPause?.Invoke();
        UpdateRunState();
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

    [RelayCommand]
    private void GoMemory() => Refresh();

    [RelayCommand]
    private void RunToAddress()
    {
        if (_runTo is not null && CanRunTo && TryParseHexAddress(BreakpointAddressHex, out uint addr))
        {
            _ = _runTo(addr);
            Refresh();
        }
    }

    [RelayCommand]
    private void CommitRegister(object? parameter)
    {
        if (parameter is not RegisterCellViewModel cell || _setRegister is null || !CanWriteRegisters)
        {
            return;
        }

        if (TryParseHexAddress(cell.Text, out uint value))
        {
            long masked = value & (cell.Bits >= 64 ? long.MaxValue : (1L << cell.Bits) - 1);
            _setRegister(cell.Name, masked);
        }

        Refresh();
    }

    [RelayCommand]
    private void ToggleFlag(object? parameter)
    {
        if (parameter is not MonitorFlagViewModel vm || _setRegister is null || !CanWriteRegisters)
        {
            return;
        }

        uint newValue = _flagsValue ^ (1u << vm.Flag.Bit);
        if (_flagsRegister is not null)
        {
            _setRegister(_flagsRegister, newValue);
        }
        else if (_flagsPairRegister is not null)
        {
            // The pair register keeps its high byte (e.g. A of AF); only the flag byte changes.
            _setRegister(_flagsPairRegister, (_flagsPairValue & ~0xFFL) | newValue);
        }

        vm.IsSet = (newValue & (1 << vm.Flag.Bit)) != 0;
        _flagsValue = newValue;
        Refresh();
    }

    [RelayCommand]
    private void CommitMemory()
    {
        if (_writeMemory is null || !CanWriteMemory)
        {
            return;
        }

        List<(uint Address, byte[] Data)> lines = ParseHexDump(MemoryHexDump);
        foreach ((uint address, byte[] data) in lines)
        {
            _writeMemory(address, data);
        }

        Refresh();
    }

    private static uint? FindRegisterValue(IReadOnlyList<CpuRegisterSnapshot> regs, string name)
    {
        foreach (CpuRegisterSnapshot reg in regs)
        {
            if (reg.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return reg.Value;
            }
        }

        return null;
    }

    private static uint ParseHexAddress(string? text, uint fallback) =>
        TryParseHexAddress(text, out uint addr) ? addr : fallback;

    private static bool TryParseHexAddress(string? text, out uint address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string cleaned = text.Trim().TrimStart('$');
        if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[2..];
        }

        return uint.TryParse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
    }

    private static string FormatHex(uint baseAddr, byte[] data)
    {
        StringBuilder sb = new(data.Length * 4);
        for (int offset = 0; offset < data.Length; offset += 16)
        {
            uint lineAddr = baseAddr + (uint)offset;
            sb.Append(CultureInfo.InvariantCulture, $"${lineAddr:X4}: ");
            int count = Math.Min(16, data.Length - offset);
            for (int i = 0; i < count; i++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{data[offset + i]:X2} ");
            }

            sb.Append('|');
            for (int i = 0; i < count; i++)
            {
                byte b = data[offset + i];
                sb.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
            }

            sb.AppendLine("|");
        }

        return sb.ToString();
    }

    private static List<(uint Address, byte[] Data)> ParseHexDump(string text)
    {
        List<(uint, byte[])> lines = [];
        foreach (string line in text.Split('\n'))
        {
            int separator = line.IndexOf('$');
            if (separator < 0)
            {
                continue;
            }

            int addressEnd = line.IndexOf(':', separator);
            if (addressEnd < 0 || !uint.TryParse(line[(separator + 1)..addressEnd].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint address))
            {
                continue;
            }

            int dataEnd = line.IndexOf('|', addressEnd);
            string dataPart = (dataEnd < 0 ? line[(addressEnd + 1)..] : line[(addressEnd + 1)..dataEnd]);
            string[] tokens = dataPart.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            List<byte> bytes = [];
            foreach (string token in tokens)
            {
                if (token.Length is 2 && byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                {
                    bytes.Add(b);
                }
            }

            if (bytes.Count > 0)
            {
                lines.Add((address, [.. bytes]));
            }
        }

        return lines;
    }
}
