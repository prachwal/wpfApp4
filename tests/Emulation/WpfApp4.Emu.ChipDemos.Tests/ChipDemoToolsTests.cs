using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.ChipDemos;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ChipDemoToolsTests
{
    [Fact, Trait("Category", "ChipDemos")]
    public void ChipBus_ShouldReadWriteMemoryPortsAndIndexedRegisters()
    {
        var memory = new ByteDevice();
        var memoryBus = ChipBus.Memory(memory);
        memoryBus.Write(3, 0x5A);
        memoryBus.Read(3).Should().Be(0x5A);
        var portBus = ChipBus.Ports(new ByteDevice(), 0x300);
        portBus.Write(2, 0xA5);
        portBus.Read(2).Should().Be(0xA5);
        var indexedBus = ChipBus.Indexed(memory, 0, 1);
        indexedBus.Write(7, 0xC3);
        indexedBus.Read(7).Should().Be(0xC3);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ChipHarness_ShouldRecordEdgesAndRunUntilCondition()
    {
        var device = new PulseDevice();
        var harness = new ChipHarness(device, 1_000_000);
        harness.Probe("OUT", () => device.Output);

        harness.RunUntil(() => harness.Edges("OUT").Count >= 3, 20, 1).Should().Be(10);

        harness.Edges("OUT").Should().Equal(2, 6, 10);
        ChipHarness.MeanPeriod(harness.Edges("OUT")).Should().Be(4);
        harness.Trace("OUT").Kind.Should().Be(TraceKind.Digital);
        harness.Trace("OUT", maxPoints: 4096).Samples.Should().HaveCount(4096);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void EventRecorder_ShouldKeepOnlyNewestEvents()
    {
        var events = new EventRecorder(2);
        events.Record(1, "A", "pierwsze");
        events.Record(2, "A", "drugie");
        events.Record(3, "A", "trzecie");
        events.All.Select(static item => item.Text).Should().Equal("drugie", "trzecie");
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void SampleClock_ShouldProduce44100SamplesWithoutDrift()
    {
        const int clockHz = 985_248;
        var clock = new SampleClock(clockHz);
        var cycles = 0;
        var samples = 0;
        while (cycles < clockHz)
        {
            var step = clock.CyclesToNextSample;
            cycles += (int)step;
            if (clock.Consume(step)) samples++;
        }
        samples.Should().Be(44_100);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void ChipAudio_ShouldRenderSamplesAtSampleClockRate()
    {
        var device = new ConstantDevice();
        var clock = new SampleClock(1_000, 100);
        var samples = new List<short>();

        ChipAudio.Render(device, clock, 100, () => 0.5, samples.Add);

        samples.Should().HaveCount(10);
        samples.Should().OnlyContain(static sample => Math.Abs(sample - 16_384) <= 1);
        device.CycleCount.Should().Be(100);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Goertzel_ShouldFindDominantToneAndReturnDecibels()
    {
        var samples = Enumerable.Range(0, 44_100).Select(i => (short)(Math.Sin(Math.Tau * 440 * i / 44_100) * 0.4 * short.MaxValue)).ToArray();

        AudioAnalysis.Goertzel(samples, 44_100, 440).Should().BeApproximately(0.4, 0.01);
        AudioAnalysis.DominantFrequency(samples, 44_100, [220, 440, 880]).Should().Be(440);
        AudioAnalysis.Db(0.5, 1).Should().BeApproximately(-6.0206, 0.001);
    }

    private sealed class ByteDevice : IMemoryMapped, IPortMapped
    {
        private readonly byte[] _registers = new byte[256];
        private byte _selected;
        public string Name => "Byte device";
        public void Reset() => Array.Clear(_registers);
        public void Advance(long cycles) { }
        public byte Read(uint offset) => offset == 1 ? _registers[_selected] : _registers[offset];
        public void Write(uint offset, byte value) { if (offset == 0) _selected = value; else if (offset == 1) _registers[_selected] = value; else _registers[offset] = value; }
        public byte In(ushort port) => _registers[port & 0xFF];
        public void Out(ushort port, byte value) => _registers[port & 0xFF] = value;
    }
    private sealed class PulseDevice : IDevice
    {
        private long _cycles;
        public string Name => "Pulse";
        public bool Output => _cycles % 4 >= 2;
        public void Reset() => _cycles = 0;
        public void Advance(long cycles) => _cycles += cycles;
    }
    private sealed class ConstantDevice : IDevice
    {
        public string Name => "Constant";
        public long CycleCount { get; private set; }
        public void Reset() => CycleCount = 0;
        public void Advance(long cycles) => CycleCount += cycles;
    }
}
