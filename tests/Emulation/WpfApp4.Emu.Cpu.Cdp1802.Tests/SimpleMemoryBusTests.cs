using Embersail.Cdp1802;
using Embersail.Core;
using Embersail.Core.Memory;

namespace Embersail.Tests;

/// <summary>Tests for the flat memory bus and 16-bit address wrap.</summary>
public sealed class SimpleMemoryBusTests
{
    [Fact]
    public void Bus_stores_bytes_at_full_sixteen_bit_addresses()
    {
        var memory = new SimpleMemoryBus();

        memory.Write(0xFFFF, 0xAB);
        memory.Write(0x0000, 0xCD);

        Assert.Equal((byte)0xAB, memory.Read(0xFFFF));
        Assert.Equal((byte)0xCD, memory.Read(0x0000));
    }

    [Fact]
    public void Program_counter_wraps_from_ffff_to_zero()
    {
        var memory = new SimpleMemoryBus();
        memory.Write(0xFFFF, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.Registers[0] = 0xFFFF;

        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x0000, cpu.State.Registers[0]);
        Assert.Equal((byte)0x00, cpu.State.Opcode);
        Assert.True(cpu.State.IsIdle);
    }
}
