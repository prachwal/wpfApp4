using WpfApp4.Emu.Cpu.Cdp1802;
using CpuSnapshot = WpfApp4.Emu.Cpu.Cdp1802.CpuSnapshot;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Checks that every writable state property participates in copying and reset policy.</summary>
public sealed class CpuStateFieldCoverageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_state_field_is_copied_snapshotted_and_has_an_explicit_reset_policy(bool heldReset)
    {
        var values = Values();
        var writable = typeof(CpuState).GetProperties().Where(property => property.SetMethod is not null).ToArray();
        Assert.Equal(writable.Select(property => property.Name).Order(), values.Keys.Order());
        var initial = new CpuState();
        foreach (var property in writable)
        {
            property.SetValue(initial, values[property.Name].Before);
        }

        for (var index = 0; index < initial.Registers.Length; index++)
        {
            initial.Registers[index] = (ushort)(0x1000 + index);
        }

        var pins = new LinePins { WaitHigh = false };
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), initial, pins: pins);
        Assert.NotSame(initial.Registers, cpu.State.Registers);
        Assert.Equal(initial.Registers, cpu.State.Registers);
        foreach (var property in writable)
        {
            AssertValue(values[property.Name].Before, property.GetValue(cpu.State));
        }

        var snapshot = cpu.Snapshot();
        var restored = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins);
        restored.Restore(snapshot);
        Assert.Equal(initial.Registers, restored.State.Registers);
        foreach (var property in writable)
        {
            AssertValue(values[property.Name].Before, property.GetValue(restored.State));
        }

        if (heldReset)
        {
            pins.ClearHigh = false;
            pins.WaitHigh = true;
            restored.Step();
        }
        else
        {
            restored.Reset();
        }

        Assert.Equal(initial.Registers, restored.State.Registers);
        foreach (var property in writable)
        {
            var expected = property.Name == nameof(CpuState.Mode) && heldReset ? CpuMode.Reset : values[property.Name].After;
            AssertValue(expected, property.GetValue(restored.State));
        }
    }

    [Fact]
    public void Constructing_in_load_mode_without_dma_is_rejected()
    {
        var pins = new LinePins { ClearHigh = false, WaitHigh = false };
        Assert.Throws<InvalidOperationException>(() => new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build(), pins: pins));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Dma_request_without_bus_fails_before_cycle_or_observer(bool input, bool output)
    {
        var pins = new LinePins();
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        var observer = new CountingObserver();
        var cpu = new Cpu(memory, pins: pins, observer: observer);
        cpu.Step();
        cpu.Step();
        var before = cpu.Snapshot();
        var starts = observer.Starts;
        var ends = observer.Ends;
        pins.DmaIn = input;
        pins.DmaOut = output;

        Assert.Throws<InvalidOperationException>(() => cpu.Step());

        var after = cpu.Snapshot();
        Assert.Equal(starts, observer.Starts);
        Assert.Equal(ends, observer.Ends);
        Assert.Equal(before.Registers.ToArray(), after.Registers.ToArray());
        foreach (var property in typeof(CpuSnapshot).GetProperties())
        {
            if (property.Name is nameof(CpuSnapshot.Registers) or nameof(CpuSnapshot.InternalRam))
            {
                continue;
            }

            Assert.Equal(property.GetValue(before), property.GetValue(after));
        }
    }

    private static Dictionary<string, (object? Before, object? After)> Values() => new()
    {
        [nameof(CpuState.D)] = ((byte)0x21, (byte)0x21),
        [nameof(CpuState.DF)] = (true, true),
        [nameof(CpuState.P)] = ((byte)2, (byte)2),
        [nameof(CpuState.X)] = ((byte)3, (byte)3),
        [nameof(CpuState.IE)] = (false, true),
        [nameof(CpuState.I)] = (true, false),
        [nameof(CpuState.N)] = (true, false),
        [nameof(CpuState.Q)] = (true, false),
        [nameof(CpuState.T)] = ((byte)0x22, (byte)0x22),
        [nameof(CpuState.Mode)] = (CpuMode.Pause, CpuMode.Pause),
        [nameof(CpuState.Cycle)] = (MachineCycle.S1, MachineCycle.Init),
        [nameof(CpuState.NextCycle)] = (MachineCycle.S2, MachineCycle.S0),
        [nameof(CpuState.Stage)] = ((byte)2, (byte)0),
        [nameof(CpuState.TempHigh)] = ((byte)0x23, (byte)0),
        [nameof(CpuState.TempLow)] = ((byte)0x24, (byte)0),
        [nameof(CpuState.ExtendedPrefixPending)] = (true, false),
        [nameof(CpuState.Counter)] = ((byte)0x25, (byte)0x25),
        [nameof(CpuState.CounterHolding)] = ((byte)0x26, (byte)0x26),
        [nameof(CpuState.CounterPrescaler)] = ((byte)7, (byte)0),
        [nameof(CpuState.CounterMode)] = (CounterTimerMode.Timer, CounterTimerMode.Stopped),
        [nameof(CpuState.CounterInterrupt)] = (true, false),
        [nameof(CpuState.CounterInterruptEnable)] = (false, true),
        [nameof(CpuState.ExternalInterruptEnable)] = (false, true),
        [nameof(CpuState.ToggleQ)] = (true, false),
        [nameof(CpuState.Dma)] = (DmaDirection.In, DmaDirection.None),
        [nameof(CpuState.Opcode)] = ((byte)0x27, (byte)0),
        [nameof(CpuState.ExtendedOpcode)] = ((byte)0x28, (byte)0),
        [nameof(CpuState.Trap)] = (new TrapInfo(Cpu.ModelName, 0x1234, 0x68), null),
        [nameof(CpuState.TotalClocks)] = (123L, 123L),
        [nameof(CpuState.IsIdle)] = (true, false),
    };

    private static void AssertValue(object? expected, object? actual)
    {
        if (expected is TrapInfo trap)
        {
            var actualTrap = Assert.IsType<TrapInfo>(actual);
            Assert.Equal(trap.Model, actualTrap.Model);
            Assert.Equal(trap.Address, actualTrap.Address);
            Assert.Equal(trap.Opcode, actualTrap.Opcode);
        }
        else
        {
            Assert.Equal(expected, actual);
        }
    }

    private sealed class CountingObserver : ICycleObserver
    {
        public int Starts { get; private set; }

        public int Ends { get; private set; }

        public void OnCycleStart(in CycleContext context) => Starts++;

        public void OnCycleEnd(in StepResult result) => Ends++;
    }
}
