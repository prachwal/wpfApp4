using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Odtwarza wyjście PIT 8253 kanału 2 przez bramkę PPI i mierzy ton głośniczka PC.</summary>
public sealed class PcSpeakerDemo : ChipDemo
{
    private const double OutputAmplitude = 0.3;
    private SpeakerRig _rig = new(1193, true);
    private SampleClock _sampleClock = new(4_772_727);

    public override string Id => "pit8253.speaker";
    public override string Chip => "PIT 8253 + PPI 8255";
    public override string Group => "IBM PC";
    public override string Title => "PIT + PPI — głośniczek PC";
    public override string Description => "Generuje ton z kanału 2 PIT, bramkowanym przez PB0 i PB1 układu PPI.";
    public override long ClockHz => 4_772_727;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Events | DemoCapabilities.Registers | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("frequencyHz", "Częstotliwość", DemoParameterKind.Number, 1000, 37, 15000, 1, "Hz"),
        new("enable", "Głośniczek", DemoParameterKind.Toggle, 1)
    ];

    protected override void OnReset()
    {
        _rig = CreateRig(Values["frequencyHz"], Values["enable"] != 0);
        _sampleClock = new(ClockHz);
        Audio = new();
    }

    protected override void OnStep(long cycles)
    {
        // Stan głośniczka zmienia się tylko przez parametry (poza OnStep), więc liczymy go raz, a nie w każdym takcie.
        var rig = _rig;
        var amplitude = rig.Speaker.State.Enabled ? OutputAmplitude : 0;
        ChipAudio.Render(rig, _sampleClock, cycles, () => rig.Pit.Channel2Output ? amplitude : -amplitude, EmitSample, average: true);
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        foreach (var frequency in new[] { 220d, 1000d, 4000d })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rig = CreateRig(frequency, true);
            var samples = Render(rig, ClockHz / 4, cancellationToken);
            var expected = Pit8253ClockHz / Math.Round(Pit8253ClockHz / frequency);
            yield return DemoCheck.WithinPercent($"PCM {frequency.ToString(CultureInfo.InvariantCulture)} Hz", expected, AudioAnalysis.ZeroCrossingFrequency(samples, 44_100), 0.5, "Hz");
            yield return DemoCheck.WithinPercent($"Speaker.State {frequency.ToString(CultureInfo.InvariantCulture)} Hz", expected, rig.Speaker.State.FrequencyHz, 0.1, "Hz");
        }

        var disabled = CreateRig(1000, false);
        var silent = Render(disabled, ClockHz / 10, cancellationToken);
        yield return DemoCheck.True("Wyłączenie głośniczka", AudioAnalysis.Rms(silent) < 0.01, "RMS < 0,01", $"RMS {AudioAnalysis.Rms(silent):F4}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key is not ("frequencyHz" or "enable")) return;
        var wasEnabled = _rig.Speaker.State.Enabled;
        _rig = CreateRig(Values["frequencyHz"], Values["enable"] != 0);
        if (wasEnabled != _rig.Speaker.State.Enabled) Record("SPK", _rig.Speaker.State.Enabled ? "włączony" : "wyłączony");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("PIT CNT2", 2, (byte)_rig.Pit.Channel2Divisor),
        new("PPI PB", 1, _rig.Ppi.PortB),
        new("PIT MODE", 2, (byte)_rig.Pit.Channel2Mode)
    ];

    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("SPK", _rig.Speaker.State.Enabled, LedColor.Green)];

    private static SpeakerRig CreateRig(double frequency, bool enabled)
    {
        var divisor = (ushort)Math.Clamp(Math.Round(Pit8253ClockHz / frequency), 2, 65535);
        var rig = new SpeakerRig(divisor, enabled);
        return rig;
    }

    private static short[] Render(SpeakerRig rig, long cycles, CancellationToken cancellationToken)
    {
        var samples = new short[(int)(cycles * 44_100 / 4_772_727)];
        var amplitude = rig.Speaker.State.Enabled ? OutputAmplitude : 0;
        var sampleClock = new SampleClock(4_772_727);
        var offset = 0;
        var remaining = cycles;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = Math.Min(remaining, 16_384);
            ChipAudio.Render(rig, sampleClock, slice, () => rig.Pit.Channel2Output ? amplitude : -amplitude, sample => samples[offset++] = sample, average: true);
            remaining -= slice;
        }
        return samples;
    }

    private const double Pit8253ClockHz = 1_193_181.8;

    private sealed class SpeakerRig : IDevice
    {
        public SpeakerRig(ushort divisor, bool enabled)
        {
            Pit = new();
            Ppi = new();
            Pit.Out(0x43, 0xB6); // kanał 2, zapis LSB/MSB, tryb 3
            Pit.Out(0x42, (byte)divisor);
            Pit.Out(0x42, (byte)(divisor >> 8));
            Ppi.Out(3, 0x80);
            Ppi.Out(1, enabled ? (byte)0x03 : (byte)0x00);
            Pit.SetGate(2, enabled);
            Speaker = new(Pit, Ppi);
        }

        public string Name => "PIT/PPI PC speaker";
        public Pit8253 Pit { get; }
        public Ppi8255 Ppi { get; }
        public PcSpeaker Speaker { get; }
        public void Reset() { Pit.Reset(); Ppi.Reset(); Speaker.Reset(); }
        public void Advance(long cycles) { Pit.Advance(cycles); Ppi.Advance(cycles); }
    }
}
