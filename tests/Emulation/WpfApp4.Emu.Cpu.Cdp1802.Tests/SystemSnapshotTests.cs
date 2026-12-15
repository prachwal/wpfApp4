using Embersail.Cdp1802;
using Embersail.Cdp1802.Trace;
using Embersail.Core;
using Embersail.Core.Memory;
using Embersail.Core.Snapshots;
using Embersail.Core.Video;

namespace Embersail.Tests;

/// <summary>Tests for the composed CPU + devices snapshot.</summary>
public sealed class SystemSnapshotTests
{
    [Fact]
    public void Long_program_replays_identical_cycles_after_coordinated_restore()
    {
        var program = new List<byte>();
        for (var index = 0; index < 64; index++)
        {
            program.AddRange(new byte[] { 0xF8, (byte)(index + 1), 0x51, 0x11, 0x52, 0x12 });
        }

        program.Add(0x00);
        var rom = new RomDevice(program.ToArray());
        var ram = new RamDevice(64);
        var framebuffer = new FramebufferDevice(512, 1);
        var bus = new MemoryMapBuilder()
            .Map("firmware", 0, program.Count, rom)
            .Map("ram", 0x1000, 64, ram)
            .Map("video", 0x2000, 64, framebuffer)
            .Build();
        var observer = new CycleTraceObserver(bus, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);
        cpu.State.Registers[1] = 0x1000;
        cpu.State.Registers[2] = 0x2000;
        var devices = new IStatefulDevice[] { ram, framebuffer };
        var firmware = new[] { rom };
        for (var index = 0; index < 187; index++)
        {
            cpu.Step();
        }

        var snapshot = SystemSnapshot.Capture(cpu, bus, devices, firmware);
        var start = observer.Count;
        for (var index = 0; index < 300; index++)
        {
            cpu.Step();
        }

        var expected = observer.Capture().Entries.ToArray()[start..];
        var expectedCpu = cpu.Snapshot();
        var expectedRam = Enumerable.Range(0, 64).Select(ram.Read).ToArray();
        var expectedVideo = Enumerable.Range(0, 64).Select(framebuffer.Read).ToArray();
        snapshot.Restore(cpu, bus, devices, firmware);
        var replayStart = observer.Count;
        for (var index = 0; index < 300; index++)
        {
            cpu.Step();
        }

        var actual = observer.Capture().Entries.ToArray()[replayStart..];
        Assert.Equal(expected.Length, actual.Length);
        Assert.Equal(300, actual.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].Index - start, actual[index].Index - replayStart);
            Assert.Equal(expected[index].Status, actual[index].Status);
            Assert.Equal(expected[index].Cycle, actual[index].Cycle);
            Assert.Equal(expected[index].Opcode, actual[index].Opcode);
            Assert.Equal(expected[index].Stage, actual[index].Stage);
            Assert.Equal(expected[index].ClocksBefore - expected[0].ClocksBefore, actual[index].ClocksBefore - actual[0].ClocksBefore);
            Assert.Equal(expected[index].ClocksAfter - expected[0].ClocksBefore, actual[index].ClocksAfter - actual[0].ClocksBefore);
            Assert.Equal(expected[index].ClocksAfter - expected[index].ClocksBefore, actual[index].ClocksAfter - actual[index].ClocksBefore);
            Assert.Equal(expected[index].Transfers.ToArray(), actual[index].Transfers.ToArray());
        }

        var actualCpu = cpu.Snapshot();
        Assert.Equal(expectedCpu.Registers.ToArray(), actualCpu.Registers.ToArray());
        Assert.Equal(expectedCpu.InternalRam.ToArray(), actualCpu.InternalRam.ToArray());
        foreach (var property in typeof(CpuSnapshot).GetProperties())
        {
            if (property.Name is nameof(CpuSnapshot.Registers) or nameof(CpuSnapshot.InternalRam))
            {
                continue;
            }

            Assert.Equal(property.GetValue(expectedCpu), property.GetValue(actualCpu));
        }

        Assert.Equal(expectedRam, Enumerable.Range(0, 64).Select(ram.Read).ToArray());
        Assert.Equal(expectedVideo, Enumerable.Range(0, 64).Select(framebuffer.Read).ToArray());
        Assert.Contains(expected, entry => entry.Transfers.ToArray().Any(transfer => transfer.Kind == TraceTransferKind.Write && transfer.Address >= 0x1000));
        Assert.Contains(expected, entry => entry.Transfers.ToArray().Any(transfer => transfer.Kind == TraceTransferKind.Write && transfer.Address >= 0x2000));
    }

    [Fact]
    public void Round_trip_restores_the_whole_state()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out var counters);
        var state = new CpuState();
        state.Registers[1] = 0x0100;
        var cpu = new Cpu(counters, state);
        cpu.Run(100);
        framebuffer.Write(0, 0b10000001);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });
        var expectedCpu = cpu.Snapshot();
        var expectedRam = new byte[ram.Size];
        for (var index = 0; index < expectedRam.Length; index++)
        {
            expectedRam[index] = ram.Read(index);
        }

        ram.Write(0, 0xFF);
        framebuffer.Write(0, 0x00);
        cpu.State.D = 0x00;
        cpu.State.Registers[1] = 0x0000;
        var reads = counters.Reads;
        var writes = counters.Writes;

        snapshot.Restore(cpu, bus, new IStatefulDevice[] { framebuffer, ram }, new[] { rom });

        var actualCpu = cpu.Snapshot();
        Assert.Equal(expectedCpu.Model, actualCpu.Model);
        Assert.Equal(expectedCpu.Profile, actualCpu.Profile);
        Assert.Equal(expectedCpu.RegistrySignature, actualCpu.RegistrySignature);
        Assert.True(expectedCpu.Registers.Span.SequenceEqual(actualCpu.Registers.Span));
        Assert.Equal(expectedCpu.D, actualCpu.D);
        Assert.Equal(expectedCpu.P, actualCpu.P);
        Assert.Equal(expectedCpu.X, actualCpu.X);
        Assert.Equal(expectedCpu.TotalClocks, actualCpu.TotalClocks);
        Assert.Equal(expectedCpu.Cycle, actualCpu.Cycle);
        for (var index = 0; index < expectedRam.Length; index++)
        {
            Assert.Equal(expectedRam[index], ram.Read(index));
        }

        Assert.Equal((byte)0b10000001, framebuffer.Read(0));
        Assert.Equal(reads, counters.Reads);
        Assert.Equal(writes, counters.Writes);
    }

    [Fact]
    public void Restore_accepts_devices_in_any_order()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out _);
        var cpu = new Cpu(bus);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });

        snapshot.Restore(cpu, bus, new IStatefulDevice[] { framebuffer, ram }, new[] { rom });

        Assert.NotNull(cpu.State);
    }

    [Fact]
    public void Restore_rejects_a_rebuilt_memory_map_and_keeps_state()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out _);
        var cpu = new Cpu(bus);
        cpu.State.D = 0x11;
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });
        var otherBus = new MemoryMapBuilder()
            .Map("firmware", 0x0000, 3, rom)
            .Map("ram", 0x0100, 0x100, ram)
            .WithUnmappedAccess(UnmappedAccessPolicy.Throw)
            .Build();
        ram.Write(0, 0xAA);
        cpu.State.D = 0x22;

        Assert.Throws<ArgumentException>(
            () => snapshot.Restore(cpu, otherBus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom }));
        Assert.Equal((byte)0x22, cpu.State.D);
        Assert.Equal((byte)0xAA, ram.Read(0));
    }

    [Fact]
    public void Restore_rejects_a_missing_device_and_keeps_state()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out _);
        var cpu = new Cpu(bus);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });
        cpu.State.D = 0x33;

        Assert.Throws<ArgumentException>(() => snapshot.Restore(cpu, bus, new IStatefulDevice[] { ram }, new[] { rom }));
        Assert.Equal((byte)0x33, cpu.State.D);
    }

    [Fact]
    public void Restore_rejects_different_firmware_and_keeps_state()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out _);
        var cpu = new Cpu(bus);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });
        var otherRom = new RomDevice(new byte[] { 0xF8, 0x43, 0x51 });
        cpu.State.D = 0x44;

        Assert.Throws<ArgumentException>(
            () => snapshot.Restore(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { otherRom }));
        Assert.Equal((byte)0x44, cpu.State.D);
    }

    [Fact]
    public void Restore_rejects_a_different_device_geometry()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out _);
        var cpu = new Cpu(bus);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });
        var otherFramebuffer = new FramebufferDevice(16, 1);
        cpu.State.D = 0x55;

        Assert.Throws<ArgumentException>(
            () => snapshot.Restore(cpu, bus, new IStatefulDevice[] { ram, otherFramebuffer }, new[] { rom }));
        Assert.Equal((byte)0x55, cpu.State.D);
    }

    [Fact]
    public void Restore_rejects_a_device_that_fails_validation_and_keeps_the_cpu()
    {
        var (rom, ram, framebuffer, bus) = BuildSystem(out _);
        var cpu = new Cpu(bus);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, framebuffer }, new[] { rom });
        var rejecting = new RejectingDevice();
        cpu.State.D = 0x66;

        Assert.Throws<ArgumentException>(
            () => snapshot.Restore(cpu, bus, new IStatefulDevice[] { ram, rejecting }, new[] { rom }));
        Assert.Equal((byte)0x66, cpu.State.D);
        Assert.Equal((byte)0x00, ram.Read(0));
    }

    [Fact]
    public void Two_ram_devices_are_snapshotted_independently()
    {
        var upper = new RamDevice(4, "ram-upper");
        var lower = new RamDevice(4, "ram-lower");
        var bus = new MemoryMapBuilder()
            .Map("upper", 0x1000, 4, upper)
            .Map("lower", 0x2000, 4, lower)
            .Build();
        var cpu = new Cpu(bus);
        upper.Write(0, 0x11);
        lower.Write(0, 0x22);
        var snapshot = SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { upper, lower }, Array.Empty<RomDevice>());

        upper.Write(0, 0x00);
        lower.Write(0, 0x00);
        snapshot.Restore(cpu, bus, new IStatefulDevice[] { lower, upper }, Array.Empty<RomDevice>());

        Assert.Equal((byte)0x11, upper.Read(0));
        Assert.Equal((byte)0x22, lower.Read(0));
    }

    [Fact]
    public void Capture_rejects_duplicate_device_identifiers()
    {
        var cpu = new Cpu(new SimpleMemoryBus());
        var ram = new RamDevice(4);
        var bus = new MemoryMapBuilder().Map("ram", 0x0000, 4, ram).Build();

        Assert.Throws<ArgumentException>(
            () => SystemSnapshot.Capture(cpu, bus, new IStatefulDevice[] { ram, ram }, Array.Empty<RomDevice>()));
    }

    private static (RomDevice Rom, RamDevice Ram, FramebufferDevice Framebuffer, MappedMemoryBus Bus) BuildSystem(out CountingBus counters)
    {
        var rom = new RomDevice(new byte[] { 0xF8, 0x42, 0x51 });
        var ram = new RamDevice(0x100);
        var framebuffer = new FramebufferDevice(8, 1);
        var bus = new MemoryMapBuilder()
            .Map("firmware", 0x0000, 3, rom)
            .Map("ram", 0x0100, 0x100, ram)
            .Map("video", 0x8000, 1, framebuffer)
            .Build();
        counters = new CountingBus(bus);
        return (rom, ram, framebuffer, bus);
    }

    private sealed class CountingBus : IMemoryBus
    {
        private readonly IMemoryBus inner;

        public CountingBus(IMemoryBus inner) => this.inner = inner;

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public byte Read(ushort address)
        {
            Reads++;
            return inner.Read(address);
        }

        public void Write(ushort address, byte value)
        {
            Writes++;
            inner.Write(address, value);
        }
    }

    private sealed class RejectingDevice : IStatefulDevice
    {
        public string DeviceId => "rejecting";

        public string Configuration => "fixed";

        public DeviceState CaptureDeviceState() => new(DeviceId, Configuration, new byte[] { 0x00 });

        public void ValidateRestore(DeviceState state) =>
            throw new ArgumentException("rejected by the device", nameof(state));

        public void RestoreDeviceState(DeviceState state) => throw new InvalidOperationException("must not run");
    }
}
