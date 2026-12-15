using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Coverage and presets of the complete CDP1802 registry.</summary>
public sealed class Cdp1802RegistryTests
{
    [Fact]
    public void Registry_resolves_all_256_positions_with_68_explicitly_undefined()
    {
        var registry = Cdp1802Registry.Create();

        Assert.Equal(256, registry.Length);
        for (var opcode = 0; opcode <= 0xFF; opcode++)
        {
            var handler = registry.HandlerFor((byte)opcode);
            Assert.NotNull(handler);
            if (opcode == 0x68)
            {
                Assert.False(registry.IsDefined((byte)opcode));
                Assert.Same(UndefinedHandler.Instance, handler);
            }
            else
            {
                Assert.True(registry.IsDefined((byte)opcode), $"0x{opcode:X2} must be defined");
            }
        }
    }

    [Fact]
    public void Registry_signature_is_stable_across_instances()
    {
        var first = Cdp1802Registry.Create();
        var second = Cdp1802Registry.Create();

        Assert.Equal(first.Signature, second.Signature);
    }

    [Fact]
    public void Minimal_alias_shares_the_complete_table()
    {
        var full = Cdp1802Registry.Create();
        var legacy = Minimal1802Registry.Create();

        Assert.Equal(full.Signature, legacy.Signature);
        Assert.False(legacy.IsDefined(0x68));
    }

    [Fact]
    public void Every_defined_opcode_executes_one_s1_cycle_without_trapping()
    {
        var io = new StubIoBus();
        for (var opcode = 0; opcode <= 0xFF; opcode++)
        {
            if (opcode == 0x68)
            {
                continue;
            }

            var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
            memory.Write(0, (byte)opcode);
            memory.Write(1, 0x00);
            memory.Write(2, 0x00);
            var cpu = new Cpu(memory, io: io);

            cpu.Step();
            var fetch = cpu.Step();
            var execute = cpu.Step();

            Assert.Equal(StepStatus.Executed, fetch.Status);
            Assert.Equal((byte)opcode, fetch.Opcode);
            Assert.Equal(StepStatus.Executed, execute.Status);
            Assert.Equal(8, execute.Clocks);
            Assert.Null(cpu.State.Trap);
        }
    }

    [Fact]
    public void Full_preset_requires_io_and_dma_adapters()
    {
        var memoryOnly = CpuBuilder.Cdp1802().WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build());
        var missingDma = CpuBuilder.Cdp1802()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithIo(new StubIoBus());
        var missingIo = CpuBuilder.Cdp1802()
            .WithBus(new MemoryMapBuilder().Ram(0, 0x10000).Build())
            .WithDma(new StubDmaBus());

        Assert.Throws<InvalidOperationException>(() => memoryOnly.Build());
        Assert.Throws<InvalidOperationException>(() => missingDma.Build());
        Assert.Throws<InvalidOperationException>(() => missingIo.Build());
    }

    [Fact]
    public void Full_preset_runs_a_program_with_the_complete_registry()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        memory.Write(2, 0x51);
        memory.Write(3, 0x00);
        var cpu = CpuBuilder.Cdp1802()
            .WithBus(memory)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .WithInitialState(state => state.Registers[1] = 0x0100)
            .Build();

        var run = cpu.Run(200);

        Assert.Equal(StepStatus.BudgetExhausted, run.Status);
        Assert.Equal((byte)0x42, cpu.State.D);
        Assert.Equal((byte)0x42, memory.Read(0x0100));
        Assert.True(cpu.State.IsIdle);
        Assert.Equal(Cdp1802Registry.Create().Signature, cpu.Snapshot().RegistrySignature);
    }

    [Fact]
    public void Full_preset_traps_on_the_undefined_68_opcode()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x68);
        var cpu = CpuBuilder.Cdp1802()
            .WithBus(memory)
            .WithIo(new StubIoBus())
            .WithDma(new StubDmaBus())
            .Build();

        var run = cpu.Run(100);

        Assert.Equal(StepStatus.Trapped, run.Status);
        Assert.Equal((byte)0x68, cpu.State.TrapOpcode);
    }

    private sealed class StubIoBus : IPortBus
    {
        public byte In(ushort port) => 0;

        public void Out(ushort port, byte value)
        {
        }
    }

    private sealed class StubDmaBus : IDmaBus
    {
        public byte ReadInput() => 0;

        public void WriteOutput(byte value)
        {
        }
    }
}
