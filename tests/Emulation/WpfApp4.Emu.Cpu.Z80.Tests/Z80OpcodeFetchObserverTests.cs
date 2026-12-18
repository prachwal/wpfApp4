using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using Xunit;

namespace WpfApp4.Emu.Cpu.Z80.Tests;

/// <summary>
/// The M1 hook that a paging device (ZX Interface 1) relies on. The Z80 core has a fast and a T-state
/// path (selected by TrackPins), so every case runs on both.
/// </summary>
public sealed class Z80OpcodeFetchObserverTests
{
    private sealed class LoggingBus : IBus, IPortBus
    {
        public readonly byte[] Ram = new byte[65536];
        public readonly List<string> Log = [];

        public byte Read(uint address)
        {
            Log.Add($"read {address:X4}");
            return Ram[address & 0xFFFF];
        }

        public void Write(uint address, byte value) => Ram[address & 0xFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private sealed class Observer(LoggingBus bus) : IZ80OpcodeFetchObserver
    {
        public Action<ushort>? Before { get; init; }
        public Action<ushort>? After { get; init; }

        public void BeforeOpcodeFetch(ushort address)
        {
            bus.Log.Add($"before {address:X4}");
            Before?.Invoke(address);
        }

        public void AfterOpcodeFetch(ushort address)
        {
            bus.Log.Add($"after {address:X4}");
            After?.Invoke(address);
        }
    }

    private static CpuZ80 CreateCpu(LoggingBus bus, bool tStatePath)
    {
        CpuZ80 cpu = new(bus, bus) { TrackPins = tStatePath };
        cpu.Reset();
        cpu.SetRegister("SP", 0xF000);
        return cpu;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void M1WaitCountsOpcodeFetchesAndHalt(bool tStatePath)
    {
        LoggingBus bus = new();
        byte[] program = [0x00, 0x3E, 1, 0xCB, 0x00, 0xED, 0x44, 0xDD, 0x21, 0x34, 0x12,
            0xDD, 0xCB, 0, 0x46, 0x76];
        program.CopyTo(bus.Ram, 0);
        CpuZ80 cpu = CreateCpu(bus, tStatePath);
        cpu.M1Wait = true;
        int[] expected = [5, 8, 10, 10, 16, 22, 5, 5];
        foreach (int cycles in expected) Assert.Equal(cycles, cpu.Step().Cycles);
        Assert.Equal(expected.Sum(), cpu.TotalCycles);
        cpu.SetRegister("IFF1", 1); cpu.SetInterruptMode(1); cpu.SetIrq(true);
        Assert.Equal(13, cpu.Step().Cycles);
        Assert.Equal(0x0038u, cpu.ProgramCounter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Observer_SeesOnlyTheFirstOpcodeFetchOfEachInstruction(bool tStatePath)
    {
        LoggingBus bus = new();
        // NOP; RLC B; NEG; LD IX,$1234; NOP
        new byte[] { 0x00, 0xCB, 0x00, 0xED, 0x44, 0xDD, 0x21, 0x34, 0x12, 0x00 }.CopyTo(bus.Ram, 0);
        CpuZ80 cpu = CreateCpu(bus, tStatePath);
        cpu.OpcodeFetchObserver = new Observer(bus);

        for (int i = 0; i < 5; i++) cpu.Step();

        Assert.Equal(
            ["before 0000", "before 0001", "before 0003", "before 0005", "before 0009"],
            bus.Log.Where(l => l.StartsWith("before", StringComparison.Ordinal)));
        int index = bus.Log.IndexOf("before 0001");
        Assert.Equal(["before 0001", "read 0001", "after 0001", "read 0002"], bus.Log.Skip(index).Take(4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Observer_CanPageMemoryBeforeAndAfterTheFetch(bool tStatePath)
    {
        LoggingBus bus = new();
        bus.Ram[0x0000] = 0x00; // NOP before paging
        CpuZ80 cpu = CreateCpu(bus, tStatePath);
        cpu.OpcodeFetchObserver = new Observer(bus)
        {
            // Paged in before the fetch: the opcode at 0000 must come from the new contents (INC A).
            Before = pc => { if (pc == 0x0000) bus.Ram[0x0000] = 0x3C; },
            // Paged out after the fetch: the opcode already read (INC B) still executes.
            After = pc => { if (pc == 0x0001) bus.Ram[0x0001] = 0x00; }
        };
        bus.Ram[0x0001] = 0x04;
        cpu.SetRegister("A", 0);
        cpu.SetRegister("B", 0);

        cpu.Step();
        cpu.Step();

        Assert.Equal(1, cpu.GetRegister("A"));
        Assert.Equal(1, cpu.GetRegister("B"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Observer_IsNotCalledWhileAnInterruptIsAccepted(bool tStatePath)
    {
        LoggingBus bus = new();
        CpuZ80 cpu = CreateCpu(bus, tStatePath);
        cpu.SetRegister("PC", 0x0008);
        cpu.SetRegister("IFF1", 1);
        cpu.SetInterruptMode(1);
        cpu.OpcodeFetchObserver = new Observer(bus);
        cpu.SetIrq(true);

        cpu.Step();

        Assert.DoesNotContain("before 0008", bus.Log);
        Assert.Equal(0x0038u, cpu.ProgramCounter);
        cpu.SetIrq(false);
        cpu.Step();
        Assert.Contains("before 0038", bus.Log);
    }
}

