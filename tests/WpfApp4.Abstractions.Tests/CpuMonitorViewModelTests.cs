using System.ComponentModel;
using System.Globalization;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

/// <summary>The generic CPU monitor renders registers, flags and memory from a definition and writes back through the session.</summary>
public sealed class CpuMonitorViewModelTests
{
    private sealed class Loc : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    private sealed class FakeDebugSession : IMachineDebugSession
    {
        public bool Available { get; set; } = true;
        public Dictionary<string, uint> Registers { get; } = new() { ["PC"] = 0x0038, ["AF"] = 0x0045, ["SP"] = 0xFF3A };
        public Dictionary<uint, byte> Memory { get; } = new();
        public uint LastReadAddress { get; private set; }
        public List<(uint Address, byte[] Data)> Written { get; } = [];
        public List<(string Name, long Value)> RegisterWrites { get; } = [];

        public bool EnsureInitialized() => true;

        public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters() =>
        [
            new("PC", Registers["PC"], 16),
            new("AF", Registers["AF"], 16),
            new("SP", Registers["SP"], 16),
        ];

        public byte[] ReadMemory(uint address, int length)
        {
            LastReadAddress = address;
            byte[] data = new byte[length];
            for (int index = 0; index < length; index++)
            {
                data[index] = Memory.TryGetValue(address + (uint)index, out byte value) ? value : (byte)0;
            }

            return data;
        }

        public string DisassembleAt(uint address, int instructionCount) => $"$0000  00  NOP";

        public bool ToggleBreakpoint(uint address) => true;

        public void ClearBreakpoints() { }

        public IReadOnlyList<uint> GetBreakpoints() => [];

        public CpuMonitorDefinition? MonitorDefinition { get; set; } = Z80LikeDefinition;

        public bool CanWriteMemory => true;

        public void WriteMemory(uint address, byte[] data)
        {
            Written.Add((address, [.. data]));
            for (int index = 0; index < data.Length; index++)
            {
                Memory[address + (uint)index] = data[index];
            }
        }

        public bool CanWriteRegisters => true;

        public void SetRegister(string name, long value) => RegisterWrites.Add((name, value));

        public static CpuMonitorDefinition Z80LikeDefinition { get; } = new(
            "Test CPU",
            [new CpuMonitorGroup("Main", [new CpuMonitorRegister("PC", 16), new CpuMonitorRegister("AF", 16), new CpuMonitorRegister("SP", 16)])],
            [new CpuMonitorFlag(7, 'S', "Sign"), new CpuMonitorFlag(0, 'C', "Carry")],
            0xFFFF)
        {
            FlagsRegister = null,
            FlagsPairRegister = "AF",
        };
    }

    private static CpuMonitorViewModel Create(FakeDebugSession session) => new(
        "Test CPU · Fake",
        new Loc(),
        isAvailable: () => session.Available,
        readRegisters: session.ReadRegisters,
        readMemory: session.ReadMemory,
        disassembleAt: session.DisassembleAt,
        stepInstruction: () => { },
        stepFrame: () => { },
        toggleBreakpoint: session.ToggleBreakpoint,
        clearBreakpoints: session.ClearBreakpoints,
        getBreakpoints: session.GetBreakpoints,
        monitorDefinition: () => session.MonitorDefinition,
        maximumAddress: 0xFFFF,
        defaultMemoryAddressHex: "4000",
        canWriteMemory: () => session.CanWriteMemory,
        writeMemory: session.WriteMemory,
        canWriteRegisters: () => session.CanWriteRegisters,
        setRegister: session.SetRegister);

    [Fact]
    public void RefreshRendersRegistersFromTheDefinition()
    {
        FakeDebugSession session = new();
        CpuMonitorViewModel vm = Create(session);

        vm.Refresh();

        CpuMonitorViewModel.MonitorGroupViewModel group = Assert.Single(vm.Groups);
        Assert.Equal("Main", group.Title);
        Assert.Equal(3, group.Cells.Count);
        Assert.Equal("$0038", group.Cells[0].Text);
        Assert.Equal("$0045", group.Cells[1].Text);
        Assert.True(vm.HasFlags);
        Assert.Equal(2, vm.Flags.Count);
        Assert.True(vm.Flags.Single(f => f.Flag.Letter == 'C').IsSet);
        Assert.False(vm.Flags.Single(f => f.Flag.Letter == 'S').IsSet);
    }

    [Fact]
    public void RefreshWithoutDefinitionFallsBackToSnapshotGroups()
    {
        FakeDebugSession session = new() { MonitorDefinition = null };
        CpuMonitorViewModel vm = Create(session);

        vm.Refresh();

        CpuMonitorViewModel.MonitorGroupViewModel group = Assert.Single(vm.Groups);
        Assert.Equal(3, group.Cells.Count);
        Assert.False(vm.HasFlags);
    }

    [Fact]
    public void RefreshWhenUnavailableLeavesEmptyState()
    {
        FakeDebugSession session = new() { Available = false };
        CpuMonitorViewModel vm = Create(session);

        vm.Refresh();

        Assert.Empty(vm.Groups);
        Assert.Empty(vm.Flags);
    }

    [Fact]
    public void TogglingAFlagWritesThePairRegisterWithTheFlippedBit()
    {
        FakeDebugSession session = new();
        session.Registers["AF"] = 0x1245;
        CpuMonitorViewModel vm = Create(session);
        vm.Refresh();
        MonitorFlagViewModel sign = vm.Flags.Single(f => f.Flag.Letter == 'S');

        vm.ToggleFlagCommand.Execute(sign);

        // The high byte (A = $12) is preserved; only the flag byte flips its sign bit.
        Assert.Equal(("AF", 0x12C5L), session.RegisterWrites.Single());
    }

    [Fact]
    public void CommittingARegisterWritesItByName()
    {
        FakeDebugSession session = new();
        CpuMonitorViewModel vm = Create(session);
        vm.Refresh();
        RegisterCellViewModel pc = vm.Groups.SelectMany(static g => g.Cells).Single(static c => c.Name == "PC");
        pc.Text = "$1234";

        vm.CommitRegisterCommand.Execute(pc);

        Assert.Equal(("PC", 0x1234L), session.RegisterWrites.Single());
    }

    [Fact]
    public void MemoryAddressPreservesUpperBits()
    {
        FakeDebugSession session = new();
        CpuMonitorViewModel vm = Create(session);
        vm.MemoryAddressHex = "12345678";

        vm.Refresh();

        Assert.Equal(0x12345678u, session.LastReadAddress);
    }

    [Fact]
    public void CommittingMemoryWritesTheEditedBytes()
    {
        FakeDebugSession session = new();
        CpuMonitorViewModel vm = Create(session);
        vm.Refresh();
        vm.MemoryHexDump = "$4000: 21 0B 40 |!.@|\n$4010: 76 |v|";

        vm.CommitMemoryCommand.Execute(null);

        Assert.Equal(2, session.Written.Count);
        Assert.Equal(0x4000u, session.Written[0].Address);
        Assert.Equal(new byte[] { 0x21, 0x0B, 0x40 }, session.Written[0].Data);
        Assert.Equal(0x4010u, session.Written[1].Address);
        Assert.Equal(new byte[] { 0x76 }, session.Written[1].Data);
    }
}
