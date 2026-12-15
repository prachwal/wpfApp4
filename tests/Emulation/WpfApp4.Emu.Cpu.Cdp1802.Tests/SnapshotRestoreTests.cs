using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Snapshot/restore tests for mid-instruction boundaries.</summary>
public sealed class SnapshotRestoreTests
{
    [Fact]
    public void Restore_after_s0_resumes_the_same_cycle_and_transfers()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x42);
        memory.Write(2, 0x00);
        var referenceObserver = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var reference = new Cpu(referenceObserver, observer: referenceObserver);
        reference.Step();
        reference.Step();
        var snapshot = reference.Snapshot();
        reference.Step();
        reference.Step();

        var resumedObserver = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var resumed = new Cpu(resumedObserver, observer: resumedObserver);
        resumed.Restore(snapshot);
        resumed.Step();
        resumed.Step();

        Assert.Equal(reference.State.D, resumed.State.D);
        Assert.True(reference.State.Registers.SequenceEqual(resumed.State.Registers));
        Assert.Equal(reference.State.TotalClocks, resumed.State.TotalClocks);
        Assert.Equal(reference.State.Cycle, resumed.State.Cycle);
        var expectedTail = referenceObserver.Capture().Entries.ToArray()[2..];
        var resumedTail = resumedObserver.Capture().Entries.ToArray();
        Assert.Equal(2, resumedTail.Length);
        for (var index = 0; index < resumedTail.Length; index++)
        {
            Assert.Equal(expectedTail[index].Status, resumedTail[index].Status);
            Assert.Equal(expectedTail[index].Cycle, resumedTail[index].Cycle);
            Assert.Equal(expectedTail[index].Opcode, resumedTail[index].Opcode);
            Assert.Equal(
                expectedTail[index].ClocksAfter - expectedTail[index].ClocksBefore,
                resumedTail[index].ClocksAfter - resumedTail[index].ClocksBefore);
            var expectedTransfers = expectedTail[index].Transfers.ToArray();
            var resumedTransfers = resumedTail[index].Transfers.ToArray();
            Assert.Equal(expectedTransfers.Length, resumedTransfers.Length);
            for (var transfer = 0; transfer < expectedTransfers.Length; transfer++)
            {
                Assert.Equal(expectedTransfers[transfer].Kind, resumedTransfers[transfer].Kind);
                Assert.Equal(expectedTransfers[transfer].Address, resumedTransfers[transfer].Address);
                Assert.Equal(expectedTransfers[transfer].Value, resumedTransfers[transfer].Value);
            }
        }
    }

    [Fact]
    public void Restore_does_not_perform_any_bus_transfer()
    {
        var memory = new CountingBus();
        memory.Write(0, 0xF8);
        memory.Write(1, 0x11);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.Step();
        var snapshot = cpu.Snapshot();
        var reads = memory.Reads;
        var writes = memory.Writes;
        var data = cpu.State.D;

        var restored = new Cpu(memory);
        restored.Restore(snapshot);

        Assert.Equal(reads, memory.Reads);
        Assert.Equal(writes, memory.Writes);
        Assert.Equal(data, restored.State.D);
        Assert.Equal(snapshot.X, restored.State.X);
        Assert.Equal(snapshot.P, restored.State.P);
    }

    [Fact]
    public void Two_processors_share_one_registry_without_sharing_state()
    {
        var registry = Minimal1802Registry.Create();
        var firstMemory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        firstMemory.Write(0, 0xF8);
        firstMemory.Write(1, 0x01);
        firstMemory.Write(2, 0x51);
        var secondMemory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        secondMemory.Write(0, 0xF8);
        secondMemory.Write(1, 0x02);
        secondMemory.Write(2, 0x51);
        var first = new Cpu(firstMemory, registry: registry);
        var second = new Cpu(secondMemory, registry: registry);
        first.State.Registers[1] = 0x0200;
        second.State.Registers[1] = 0x0300;

        first.Run(100);
        second.Run(100);

        Assert.Equal((byte)0x01, first.State.D);
        Assert.Equal((byte)0x02, second.State.D);
        Assert.NotSame(first.State.Registers, second.State.Registers);
        Assert.Equal((ushort)0x0200, first.State.Registers[1]);
        Assert.Equal((ushort)0x0300, second.State.Registers[1]);
        Assert.Equal(registry.Signature, first.Snapshot().RegistrySignature);
    }

    private sealed class CountingBus : IBus
    {
        private readonly byte[] memory = new byte[65536];

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public byte Read(uint address)
        {
            Reads++;
            return memory[address];
        }

        public void Write(uint address, byte value)
        {
            Writes++;
            memory[address] = value;
        }
    }
}
