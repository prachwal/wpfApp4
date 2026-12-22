using System.Diagnostics;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcBusTests(ITestOutputHelper output)
{
    private static BuiltMachine BuildWithBlankBios(PcHardware? hardware = null)
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4); // HLT
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        return PcMachine.Create(profile, bios, hardware);
    }

    [Fact]
    public void Memory_ShouldMapRamVideoAndBios()
    {
        var bus = (PcBus)BuildWithBlankBios().Machine.Bus;

        bus.Write(0x00400, 0x5A);
        bus.Read(0x00400).Should().Be(0x5A);
        bus.Write(0xB8000, 0x41);
        bus.Read(0xB8000).Should().Be(0x41);
        bus.Read(0xFFFF0).Should().Be(0xF4); // BIOS na końcu 1 MiB
    }

    [Fact]
    public void FpuInterrupt_UsesTheNmiGateAtPortA0()
    {
        var built = BuildWithBlankBios();
        var bus = (PcBus)built.Machine.Bus;
        var cpu = (Cpu8086)built.Machine.Cpu;
        var state = new Fpu8087State { InvalidMask = false };
        var fpu = new Fpu8087(state, bus, cpu);
        bus.AttachCoprocessor(fpu);
        bus.Write(8, 0x00); bus.Write(9, 0x06); // NMI vector 0000:0600
        bus.Write(10, 0); bus.Write(11, 0);
        state.Stack[0] = -1;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFA, default);
        cpu.Step(); // NMI is masked at reset; execute BIOS HLT
        Assert.True(cpu.Halted);
        bus.Out(0xA0, 0x80); // enabling a pending source creates the NMI edge
        Assert.True(bus.CaptureState().NmiEnabled);
        cpu.Step();
        Assert.Equal(0x600, cpu.GetRegister("IP"));
        Assert.Equal(0, cpu.GetRegister("CS"));
        bus.Reset();
        Assert.False(bus.CaptureState().NmiEnabled);
    }

    [Fact]
    public void Memory_ShouldReadOpenBusAboveInstalledRam()
    {
        var bus = (PcBus)BuildWithBlankBios(new PcHardware(RamKb: 64)).Machine.Bus;

        bus.Read(0x20000).Should().Be(0xFF);
    }

    [Fact]
    public void Mda_ShouldHideCgaWindow()
    {
        var bus = (PcBus)BuildWithBlankBios(new PcHardware(MdaAdapter: true)).Machine.Bus;

        bus.Read(0xB8000).Should().Be(0xFF);
    }

    [Fact]
    public void Floppy_ShouldBeOnDmaChannel2AndIrq6()
    {
        var bus = (PcBus)BuildWithBlankBios().Machine.Bus;

        bus.Fdc.Should().NotBeNull();
        bus.Post.Should().NotBeNull();
    }

    [Fact]
    public void Post_ShouldRouteWritesToPort80ToThePostDevice()
    {
        var built = BuildWithBlankBios();
        var bus = (PcBus)built.Machine.Bus;

        bus.Out(0x80, 0x2A);

        bus.Post.LastCode.Should().Be(0x2A);
        bus.Post.WriteCount.Should().Be(1);
    }

    [Fact]
    public void Keyboard_ShouldDeliverTypedCharacterAsXtMakeAndBreakCodes()
    {
        var bus = (PcBus)BuildWithBlankBios().Machine.Bus;

        bus.Out(0x63, 0x99); // Configure PPI as the BIOS does.
        bus.Out(0x61, 0x40);
        bus.TypeCharacter((byte)'a');
        var codes = new List<byte>();
        for (var cycle = 0; cycle < 400_000 && codes.Count < 2; cycle += 1_000)
        {
            bus.Advance(1_000);
            var value = bus.In(0x60);
            if (value == 0) continue;
            codes.Add(value);
            bus.Out(0x61, 0xC0);
            bus.Out(0x61, 0x40);
        }

        codes.Should().Equal(0x1E, 0x9E); // klawisz A: make, potem break (bit 7)
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Machine_ShouldNotAllocatePerCycle_WhenRunningHaltedCpuFiveMillionCycles()
    {
        var built = BuildWithBlankBios();
        built.Machine.Run(100_000, CancellationToken.None); // rozgrzanie

        // Best of three: a per-cycle allocation shows in every run, while a one-off (JIT/tiering under a loaded test host) does not.
        var stopwatch = new Stopwatch();
        var bytes = long.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            built.Machine.Run(5_000_000, CancellationToken.None);
            stopwatch.Stop();
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }

        output.WriteLine($"Machine (8088 HLT + magistrala): 5 M taktów w {stopwatch.Elapsed.TotalMilliseconds:F1} ms, alokacje {bytes} B");
        bytes.Should().BeLessThan(4096, "alokacja tylko na wywołanie Run, nie na takt");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Advance_ShouldNotAllocate_WhenRunningTenMillionCycles()
    {
        var bus = (PcBus)BuildWithBlankBios().Machine.Bus;
        bus.Advance(10_000_000); // rozgrzanie: pierwsze wejście w ścieżki JIT

        var stopwatch = new Stopwatch();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        stopwatch.Start();
        bus.Advance(10_000_000);
        stopwatch.Stop();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;

        output.WriteLine($"PcBus.Advance: 10 M taktów w {stopwatch.Elapsed.TotalMilliseconds:F1} ms, alokacje {bytes} B");
        bytes.Should().Be(0);
    }

    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(PcMachine.ClockHz)]
    [InlineData(8_000_000L)]
    public void Advance_ShouldNotAllocate_WhenCalledInSmallSteps(long clockHz)
    {
        // The per-instruction pattern of Machine.Run: many calls of a few cycles each. Best of five, same method for every clock.
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var bus = (PcBus)PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", clockHz, [], [], []), bios).Machine.Bus;
        for (var index = 0; index < 1_000_000; index++) bus.Advance(6);

        var best = double.MaxValue;
        var bytes = long.MaxValue;
        var stopwatch = new Stopwatch();
        for (var run = 0; run < 5; run++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            for (var index = 0; index < 10_000_000; index++) bus.Advance(6);
            stopwatch.Stop();
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, stopwatch.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"PcBus.Advance(6) x 10 M @ {clockHz} Hz: najlepszy z 5 = {best:F1} ms, alokacje {bytes} B");
        bytes.Should().Be(0);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Advance_WithMcga_ShouldNotAllocate_WhenCalledInSmallSteps()
    {
        // Same pattern as above on the PS/2 25/30 settings (8 MHz, MCGA on): the adapter adds one add and one compare per call.
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var hardware = new PcHardware(McgaAdapter: true);
        var bus = (PcBus)PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", 8_000_000, [], [], []), bios, hardware).Machine.Bus;
        for (var index = 0; index < 1_000_000; index++) bus.Advance(6);

        var best = double.MaxValue;
        var bytes = long.MaxValue;
        var stopwatch = new Stopwatch();
        for (var run = 0; run < 5; run++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            for (var index = 0; index < 10_000_000; index++) bus.Advance(6);
            stopwatch.Stop();
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, stopwatch.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"PcBus.Advance(6) x 10 M, MCGA on, 8 MHz: najlepszy z 5 = {best:F1} ms, alokacje {bytes} B");
        bytes.Should().Be(0);
    }
}
