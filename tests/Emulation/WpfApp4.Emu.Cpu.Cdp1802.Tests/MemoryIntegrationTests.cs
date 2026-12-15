using Embersail.Cdp1802;
using Embersail.Core;
using Embersail.Core.Memory;

namespace Embersail.Tests;

/// <summary>Integration tests for the CPU over mapped memory devices.</summary>
public sealed class MemoryIntegrationTests
{
    [Fact]
    public void Run_below_cycle_cost_does_not_touch_the_bus()
    {
        var bus = new SpyMemoryBus();
        var cpu = new Cpu(bus);

        var result = cpu.Run(7);

        Assert.Equal(0, result.Clocks);
        Assert.Equal(0, bus.Reads);
        Assert.Equal(0, bus.Writes);
    }

    [Fact]
    public void Ldi_reads_from_rom_and_str_writes_to_ram()
    {
        var rom = new RomDevice(new byte[] { 0xF8, 0x42, 0x51, 0x00 });
        var ram = new RamDevice(0x100);
        var bus = new MemoryMapBuilder()
            .Map("firmware", 0x0000, 4, rom)
            .Map("ram", 0x0100, 0x100, ram)
            .Build();
        var state = new CpuState();
        state.Registers[1] = 0x0100;
        var cpu = new Cpu(bus, state);

        cpu.Run(100);

        Assert.Equal((byte)0x42, cpu.State.D);
        Assert.Equal((byte)0x42, ram.Read(0));
    }

    [Fact]
    public void Store_to_a_rom_region_is_ignored_without_touching_the_image()
    {
        var rom = new RomDevice(new byte[] { 0xF8, 0x42, 0x51 });
        var bus = new MemoryMapBuilder()
            .Map("firmware", 0x0000, 3, rom)
            .Build();
        var state = new CpuState();
        state.Registers[1] = 0x0002;
        var cpu = new Cpu(bus, state);

        cpu.Run(100);

        Assert.Equal((byte)0x51, rom.Read(2));
    }

    [Fact]
    public void Try_peek_reads_without_triggering_device_side_effects()
    {
        var device = new CountingDevice();
        var bus = new MemoryMapBuilder()
            .Map("device", 0x8000, 4, device)
            .Build();
        bus.Write(0x8001, 0x5A);

        var peeked = bus.TryPeek(0x8001, out var value);

        Assert.True(peeked);
        Assert.Equal((byte)0x5A, value);
        Assert.Equal(0, device.Reads);
    }

    [Fact]
    public void Unmapped_read_does_not_call_any_device()
    {
        var device = new CountingDevice();
        var bus = new MemoryMapBuilder()
            .Map("device", 0x8000, 4, device)
            .Build();

        Assert.Equal((byte)0xFF, bus.Read(0x0000));
        Assert.Equal(0, device.Reads);
    }

    private sealed class SpyMemoryBus : IMemoryBus
    {
        private readonly byte[] memory = new byte[65536];

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public byte Read(ushort address)
        {
            Reads++;
            return memory[address];
        }

        public void Write(ushort address, byte value)
        {
            Writes++;
            memory[address] = value;
        }
    }

    private sealed class CountingDevice : IMemoryDevice, IMemoryInspectable
    {
        private readonly byte[] contents = new byte[4];

        public int Reads { get; private set; }

        public int Size => contents.Length;

        public byte Read(int offset)
        {
            Reads++;
            return contents[offset];
        }

        public void Write(int offset, byte value) => contents[offset] = value;

        public bool TryPeek(int offset, out byte value)
        {
            value = contents[offset];
            return true;
        }
    }
}
