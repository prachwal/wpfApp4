using System.Diagnostics;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcAudioContinuityTests(ITestOutputHelper output)
{
    [Fact]
    public void AtHalt_ContinuesClockingSpeakerAndDevices()
    {
        var profile = new WpfApp4.Emu.Runtime.Profiles.MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, PcAtMachine.CreateTestBios(),
            PcAtHardware.Default with { CmosDirectory = AtTestSupport.TempCmosDirectory() });
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        built.Machine.Reset();
        bus.Out(0x61, 2);
        var result = built.Machine.Run(600_000, CancellationToken.None);
        Assert.True(built.Machine.Cpu.Halted);
        Assert.True(result.CyclesExecuted >= 600_000);
        short[] samples = new short[441];
        Assert.Equal(samples.Length, bus.ReadSamples(samples));
    }

    [Fact]
    public void AtPrefill_KeepsSpeakerAndSilentFmOnTheSameTimeline()
    {
        var mixed = new AtBus(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios(), adLib: true);
        var reference = new AtBus(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios());
        foreach (var bus in new[] { mixed, reference })
        {
            bus.Out(0x61, 2);
            bus.Advance(100_000);
            bus.Out(0x61, 0);
            bus.Advance(200_000);
        }
        short[] early = new short[441];
        Assert.Equal(0, mixed.ReadSamples(early));
        Assert.All(early, sample => Assert.Equal(0, sample));
        mixed.Advance(1_000_000);
        reference.Advance(1_000_000);
        short[] actual = new short[441], expected = new short[441];
        Assert.Equal(441, mixed.ReadSamples(actual));
        Assert.Equal(441, reference.ReadSamples(expected));
        Assert.Equal(expected, actual);
        Assert.Equal(0, mixed.AudioUnderruns);
    }

    [Fact]
    public void AdvanceAndMix_ReleaseMeasurement()
    {
        var bus = new AtBus(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios(), adLib: true);
        short[] samples = new short[441];
        for (int i = 0; i < 20; i++) { bus.Advance(60_000); bus.ReadSamples(samples); }
        long best = long.MaxValue, allocated = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 100; i++) { bus.Advance(60_000); bus.ReadSamples(samples); }
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"AT exact audio 100 x 60k cycles / 441 samples: best of 5 {best * 1000.0 / Stopwatch.Frequency:F2} ms, {allocated} B, underruns {bus.AudioUnderruns}");
        Assert.True(allocated < 4096);
    }

    [Fact]
    public void AtPrefill_HandlesNativeChipSampleBoundary()
    {
        var bus = new AtBus(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios(), adLib: true);
        bus.Advance(600_000);
        Assert.Equal(4409, bus.SpeakerSound.AvailableSamples);
        Assert.Equal(4410, bus.AdLib!.AvailableSamples);
        short[] samples = new short[4410];
        Assert.Equal(4410, bus.ReadSamples(samples));
    }

    [Fact]
    public void PcThreeSources_StayContinuousAcrossExactCycleBatchesAndRestore()
    {
        var profile = new WpfApp4.Emu.Runtime.Profiles.MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var build = PcMachine.Create(profile, new byte[0x10000], new PcHardware(SoundBlaster: true, Covox: true));
        var bus = Assert.IsType<PcBus>(build.Machine.Bus);
        bus.Out(0x63, 0x99); bus.Out(0x61, 2);
        short[] samples = new short[441];
        bus.Advance(PcMachine.ClockHz / 8);
        long previous = 0;
        bool audible = false;
        for (int step = 1; step <= 500; step++)
        {
            long target = step * PcMachine.ClockHz / 100;
            bus.Out(0x378, (byte)(step % 2 == 0 ? 0x40 : 0xC0));
            bus.Advance(target - previous); previous = target;
            Assert.Equal(samples.Length, bus.ReadSamples(samples));
            audible |= samples.Any(sample => sample != 0);
        }
        Assert.True(audible);
        Assert.Equal(0, bus.AudioUnderruns);
        var state = bus.CaptureState();
        bus.RestoreState(state);
        bus.Advance(PcMachine.ClockHz / 8);
        Assert.Equal(samples.Length, bus.ReadSamples(samples));
        Assert.Equal(0, bus.AudioUnderruns);
    }
}
