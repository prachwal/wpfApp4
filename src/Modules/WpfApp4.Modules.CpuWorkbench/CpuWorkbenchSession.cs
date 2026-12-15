using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Cpu.M6809;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.I8080;
using WpfApp4.Emu.Cpu.I8085;
using WpfApp4.Emu.Cpu.Lr35902;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Services;

namespace WpfApp4.Modules.CpuWorkbench;

public sealed class CpuWorkbenchSession : IMachineDebugSession, IBus, IPortBus
{
    public static IReadOnlyList<string> Profiles { get; } =
        ["1802", "6502", "Z80", "6809", "68000", "8080", "8085", "SM83", "8086", "286", "386", "486"];
    private readonly Dictionary<uint, byte[]> _pages = [];
    private readonly HashSet<uint> _breakpoints = [];
    private IDebuggableCpu _cpu;
    public string Profile { get; private set; }
    public uint MaximumDebugAddress => Profile switch
    {
        "68000" or "286" => 0xFFFFFF,
        "8086" => 0xFFFFF,
        "386" or "486" => uint.MaxValue,
        _ => 0xFFFF
    };
    public bool CanWriteMemory => true;
    public CpuMonitorDefinition? MonitorDefinition => Profile switch
    {
        "1802" => Cdp1802Monitor.Instance,
        "6502" => Mos6502Monitor.Instance,
        "Z80" => Z80Monitor.Instance,
        _ => null
    };
    public bool CanWriteRegisters => true;
    public CpuWorkbenchSession(string profile = "6502")
    {
        Profile = profile;
        _cpu = CreateCpu(profile);
        Reset();
    }
    private IDebuggableCpu CreateCpu(string profile) => profile switch
    {
        "1802" => new Cpu(memory: this, io: this),
        "6502" => new Cpu6502(this),
        "Z80" => new CpuZ80(this, this),
        "6809" => new Cpu6809(this),
        "68000" => new Cpu68000(this),
        "8080" => new Cpu8080(this, this),
        "8085" => new Intel8085Cpu(this, this),
        "SM83" => new Lr35902Cpu(this),
        "8086" => new Cpu8086(this, this),
        "286" => new Cpu80286(this, this),
        "386" => new Cpu80386(this, this),
        "486" => new Cpu80386(this, this, Cpu80386Model.I80486DX),
        _ => throw new ArgumentException("Unknown CPU profile.", nameof(profile))
    };
    public void Select(string profile)
    {
        if (!Profiles.Contains(profile)) throw new ArgumentException("Unknown CPU profile.", nameof(profile));
        Profile = profile;
        _pages.Clear();
        _breakpoints.Clear();
        _cpu = CreateCpu(profile);
        Reset();
    }
    public bool EnsureInitialized() => true;
    public byte Read(uint address) => _pages.TryGetValue(address >> 12, out byte[]? page) ? page[address & 4095] : (byte)0;
    public void Write(uint address, byte value)
    {
        uint key = address >> 12;
        if (!_pages.TryGetValue(key, out byte[]? page)) _pages[key] = page = new byte[4096];
        page[address & 4095] = value;
    }
    public byte In(ushort port) => 0xFF;
    public void Out(ushort port, byte value) { }
    public byte[] ReadMemory(uint address, int length)
    {
        if (length < 0 || length > 65536) throw new ArgumentOutOfRangeException(nameof(length));
        byte[] result = new byte[length];
        for (int i = 0; i < length && (ulong)address + (uint)i <= MaximumDebugAddress; i++)
            result[i] = Read(address + (uint)i);
        return result;
    }
    public void WriteMemory(uint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0 || (ulong)address + (uint)data.Length - 1 > MaximumDebugAddress)
            throw new ArgumentOutOfRangeException(nameof(address));
        for (int i = 0; i < data.Length; i++) Write(address + (uint)i, data[i]);
    }
    public void Load(uint address, byte[] data, uint entry)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0 || (ulong)address + (uint)data.Length - 1 > MaximumDebugAddress || !ValidEntry(entry))
            throw new ArgumentOutOfRangeException(nameof(address));
        WriteMemory(address, data);
        Reset();
        SetEntry(entry);
    }
    public void Reset()
    {
        _cpu.Reset();
        // CDP1802 initializes P and R0 during its first reset cycle.
        if (Profile == "1802") _cpu.Step();
    }
    private void SetEntry(uint entry)
    {
        if (Profile == "1802")
        {
            _cpu.SetRegister("P", 0);
            _cpu.SetRegister("R0", entry);
        }
        else if (Profile is "386" or "486")
        {
            uint segment = Math.Min(entry >> 4, 0xFFFFu);
            _cpu.SetRegister("CS", segment);
            _cpu.SetRegister("EIP", entry - (segment << 4));
        }
        else _cpu.SetRegister("PC", entry);
    }
    private bool ValidEntry(uint entry) =>
        entry <= MaximumDebugAddress &&
        (Profile is not ("286" or "386" or "486") || entry <= 0x10FFEF) &&
        (Profile != "68000" || (entry & 1) == 0);
    public uint Pc => _cpu.ProgramCounter;
    public bool Halted => _cpu.Halted || _cpu is ICpuShutdownState { Shutdown: true };
    public CpuStepResult Step() => _cpu.Step();
    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        List<CpuRegisterSnapshot> result = _cpu.Registers.Select(r => new CpuRegisterSnapshot(r.Name, unchecked((uint)r.Value), r.Bits)).ToList();
        if (!result.Any(r => r.Name == "PC")) result.Insert(0, new("PC", Pc, MaximumDebugAddress <= 0xFFFF ? 16 : 32));
        return result;
    }
    public void SetRegister(string name, long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, uint.MaxValue);
        if (name == "PC" && !ValidEntry((uint)value)) throw new ArgumentOutOfRangeException(nameof(value));
        if (name == "PC") SetEntry(unchecked((uint)value));
        else _cpu.SetRegister(name, value);
    }
    public string DisassembleAt(uint address, int instructionCount)
    {
        int count = Math.Clamp(instructionCount, 0, 64);
        byte Byte16(ushort a) => Read(a);
        return Profile switch
        {
            "6502" => Disassembler6502.Disassemble((ushort)address, count, Byte16, (ushort)Pc),
            "1802" => DisassemblerCdp1802.Disassemble(Byte16, (ushort)address, count),
            "Z80" => DisassemblerZ80.Disassemble(Byte16, (ushort)address, count),
            "6809" => Disassembler6809.Disassemble((ushort)address, count, Byte16, (ushort)Pc),
            "68000" => Disassembler68000.Disassemble(address, count, Read, Pc),
            _ => string.Join(Environment.NewLine, Enumerable.Range(0, count)
                .Where(i => (ulong)address + (uint)i <= MaximumDebugAddress)
                .Select(i => string.Create(CultureInfo.InvariantCulture, $"{address + (uint)i:X8}  {Read(address + (uint)i):X2}  .byte")))
        };
    }
    public bool ToggleBreakpoint(uint address)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(address, MaximumDebugAddress);
        if (_breakpoints.Remove(address)) return false;
        return _breakpoints.Add(address);
    }
    public void ClearBreakpoints() => _breakpoints.Clear();
    public IReadOnlyList<uint> GetBreakpoints() => _breakpoints.Order().ToArray();
    public bool AtBreakpoint => _breakpoints.Contains(Pc);
}

