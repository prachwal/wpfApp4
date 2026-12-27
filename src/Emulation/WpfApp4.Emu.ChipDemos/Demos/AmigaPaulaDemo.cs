using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Prezentuje cztery 8-bitowe kanały audio DMA układu Paula, modulację ADKCON oraz filtr dolnoprzepustowy LED.</summary>
public sealed class AmigaPaulaDemo : ChipDemo
{
    private const int SampleWords = 32;
    private const int SampleBytes = SampleWords * 2;
    private const int ChannelStride = 0x100;

    private static readonly ushort[] ChannelPeriods = [252, 200, 168, 126];
    private static readonly DemoParameter FilterParameter = new("filter", "Filtr dolnoprzepustowy diody (~3,2 kHz)", DemoParameterKind.Toggle, 0);
    private static readonly DemoParameter ChannelParameter = new("channel", "Kanał audio", DemoParameterKind.Choice, -1, -1, 3, Choices:
    [
        new DemoChoice(-1, "Sekwencja 4 kanałów + miks"),
        new DemoChoice(0, "AUD0 (L)"),
        new DemoChoice(1, "AUD1 (P)"),
        new DemoChoice(2, "AUD2 (P)"),
        new DemoChoice(3, "AUD3 (L)"),
    ]);

    private readonly AmigaPaulaAudio _paula = new();
    private readonly byte[] _chipRam = CreateWaveforms();
    private readonly short[] _buffer = new short[2048];
    private long _elapsed;
    private int _part = -1;
    private bool _filterEnabled;

    public override string Id => "amiga.paula";
    public override string Chip => "Paula";
    public override string Group => "Amiga";
    public override string Title => "Amiga — Paula: cztery kanały DMA i filtr LED";
    public override string Description => "Cztery 8-bitowe kanały DMA układu Paula (AUD0/AUD3 lewy, AUD1/AUD2 prawy), modulacja ADKCON oraz analogowy filtr dolnoprzepustowy LED (~3,2 kHz).";
    public override long ClockHz => AmigaProfile.All[0].CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events;
    public override IReadOnlyList<DemoParameter> Parameters => [FilterParameter, ChannelParameter];

    protected override void OnReset()
    {
        Audio = new();
        _elapsed = 0;
        _part = -1;
        _filterEnabled = Values["filter"] != 0;
        _paula.Reset();
        _paula.Attach(addr => _chipRam[addr & (uint)(_chipRam.Length - 1)], (bit, active) =>
        {
            if (active && bit is >= 7 and <= 10) Record("IRQ", $"AUD{bit - 7} (bit {bit})");
        });
        _paula.SetFilterEnabled(_filterEnabled);
        var selected = (int)Values["channel"];
        SetPart(selected < 0 ? 0 : selected);
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "filter")
        {
            _filterEnabled = value != 0;
            _paula.SetFilterEnabled(_filterEnabled);
            Record("filter", _filterEnabled ? "Filtr LED włączony (~3,2 kHz)" : "Filtr LED wyłączony");
            return;
        }

        if (key == "channel")
        {
            _elapsed = 0;
            _part = -1;
            var selected = (int)value;
            SetPart(selected < 0 ? 0 : selected);
        }
    }

    protected override void OnStep(long cycles)
    {
        var sequenceMode = (int)Values["channel"] < 0;
        var partLength = ClockHz / 2;
        var remaining = cycles;
        while (remaining > 0)
        {
            var maxChunk = 160L;
            if (sequenceMode)
            {
                var boundary = partLength - (_elapsed % partLength);
                maxChunk = Math.Min(maxChunk, boundary);
                var nextPart = (int)(_elapsed / partLength) % 5;
                if (nextPart != _part) SetPart(nextPart);
            }

            var chunk = Math.Min(remaining, maxChunk);
            _paula.Advance(chunk);
            _elapsed += chunk;
            remaining -= chunk;

            int frames;
            do
            {
                frames = _paula.ReadStereoSamples(_buffer);
                for (var i = 0; i < frames; i++)
                {
                    var mono = (_buffer[i * 2] + _buffer[i * 2 + 1]) / 2;
                    EmitSample((short)mono);
                }
            }
            while (frames == _buffer.Length / 2);
        }
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var registers = new RegisterView[10];
        for (var ch = 0; ch < 4; ch++)
        {
            var (period, volume) = _paula.GetChannelState(ch);
            registers[ch] = new($"AUD{ch}PER", 0x0A6 + ch * 0x10, (byte)Math.Clamp(period / 2, 0, 255), $"0x{period:X4} ({period})");
            registers[4 + ch] = new($"AUD{ch}VOL", 0x0A8 + ch * 0x10, volume);
        }

        var dmacon = _paula.Dmacon;
        registers[8] = new("DMACON", 0x096, (byte)(dmacon & 0xFF), $"0x{dmacon:X4}");
        registers[9] = new("FILTER", 0x000, (byte)(_paula.FilterEnabled ? 1 : 0), _paula.FilterEnabled ? "ON (~3.2 kHz)" : "OFF");
        return registers;
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        var clockHz = AmigaProfile.All[0].CpuClockHz;
        var stereo = new short[4096];

        // 1. Każdy z 4 kanałów DMA gra na właściwej stronie stereo i zgłasza przerwanie startu DMA (bit 7..10).
        for (var ch = 0; ch < 4; ch++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var interrupts = new List<int>();
            var paula = new AmigaPaulaAudio();
            paula.Attach(addr => _chipRam[addr & (uint)(_chipRam.Length - 1)], (bit, active) => { if (active) interrupts.Add(bit); });
            ConfigureChannel(paula, ch, (uint)(ch * ChannelStride), SampleWords, 200, 64);
            paula.SetControl((ushort)(0x0200 | (1 << ch)), 0);
            AdvanceSampleAccurate(paula, clockHz / 20);
            var frames = paula.ReadStereoSamples(stereo);

            var leftActive = false;
            var rightActive = false;
            for (var i = 0; i < frames; i++)
            {
                if (stereo[i * 2] != 0) leftActive = true;
                if (stereo[i * 2 + 1] != 0) rightActive = true;
            }

            var expectLeft = ch is 0 or 3;
            var stereoOk = expectLeft ? (leftActive && !rightActive) : (rightActive && !leftActive);
            var expectedSide = expectLeft ? "lewy (L!=0, R=0)" : "prawy (L=0, R!=0)";
            var actualSide = $"L={(leftActive ? "aktywny" : "0")}, R={(rightActive ? "aktywny" : "0")}";
            yield return DemoCheck.True($"DMA AUD{ch}: kierowanie stereo", stereoOk, expectedSide, actualSide);

            var expectedIrq = 7 + ch;
            yield return DemoCheck.True($"DMA AUD{ch}: przerwanie startu (bit {expectedIrq})", interrupts.Contains(expectedIrq),
                $"bit {expectedIrq}", interrupts.Count > 0 ? string.Join(",", interrupts) : "brak");
        }

        // 2. Filtr LED (~3,2 kHz) tłumi składową wysokoczęstotliwościową względem sygnału bez filtra.
        cancellationToken.ThrowIfCancellationRequested();
        var unfilteredRms = MeasureHighFrequencyLeftRms(filterEnabled: false);
        var filteredRms = MeasureHighFrequencyLeftRms(filterEnabled: true);
        var db = AudioAnalysis.Db(filteredRms, unfilteredRms);
        yield return DemoCheck.True("Filtr LED tłumi wysoką częstotliwość", filteredRms < unfilteredRms && db <= -3.0,
            "tłumienie ≥ 3 dB", $"{db:F1} dB (RMS {unfilteredRms:F3} -> {filteredRms:F3})");

        // 3. Modulacja głośności ADKCON: AUD0 moduluje AUD1 i zostaje skonsumowany (brak dźwięku po lewej).
        cancellationToken.ThrowIfCancellationRequested();
        var modRam = new byte[16];
        // AUD0: słowo 0x0010 -> modulowana głośność = 16; AUD1: stała próbka +127 (0x7F)
        modRam[0] = 0x00; modRam[1] = 0x10;
        modRam[4] = 0x7F; modRam[5] = 0x7F;
        var modPaula = new AmigaPaulaAudio();
        modPaula.Attach(addr => modRam[addr & 0xF], static (_, _) => { });
        ConfigureChannel(modPaula, 0, 0, 1, 120, 64);
        ConfigureChannel(modPaula, 1, 4, 1, 120, 64);
        modPaula.SetControl(0x0203, 0x0001); // DMAEN + AUD0 + AUD1, ADKCON bit 0 = USE0V1
        modPaula.Advance(AmigaProfile.CpuCyclesPerLine * 2 + 480); // 2-slot DMA startup delay + 1 word DMA dla AUD0 i AUD1
        var modFrames = modPaula.ReadStereoSamples(stereo);
        short maxLeft = 0;
        short maxRight = 0;
        for (var i = 0; i < modFrames; i++)
        {
            maxLeft = Math.Max(maxLeft, Math.Abs(stereo[i * 2]));
            maxRight = Math.Max(maxRight, Math.Abs(stereo[i * 2 + 1]));
        }
        // Bez modulacji głośność 64 dałaby 32512; przy modulacji 16 spodziewamy się 127 * 16 * 256 / 64 = 8128.
        yield return DemoCheck.True("ADKCON: AUD0 moduluje głośność AUD1", maxLeft == 0 && maxRight is > 0 and <= 8128,
            "L=0, R=8128", $"L={maxLeft}, R={maxRight}");
    }

    private void SetPart(int part)
    {
        _part = part;
        _paula.SetControl(0, 0);
        for (var ch = 0; ch < 4; ch++)
        {
            var enabled = part == 4 || part == ch;
            ConfigureChannel(_paula, ch, (uint)(ch * ChannelStride), SampleWords, ChannelPeriods[ch], enabled ? (byte)64 : (byte)0);
        }

        var mask = part == 4 ? 0x0F : (1 << part);
        _paula.SetControl((ushort)(0x0200 | mask), 0);
        _paula.SetFilterEnabled(_filterEnabled);
        Record("audio", part == 4 ? "Miks czterech kanałów (AUD0-AUD3)" : $"Kanał AUD{part} ({(part is 0 or 3 ? "L" : "P")})");
    }

    private static void ConfigureChannel(AmigaPaulaAudio paula, int channel, uint location, ushort length, ushort period, byte volume)
    {
        var baseOffset = (ushort)(0x0A0 + channel * 0x10);
        paula.WriteRegister(baseOffset, (ushort)(location >> 16));
        paula.WriteRegister((ushort)(baseOffset + 2), (ushort)location);
        paula.WriteRegister((ushort)(baseOffset + 4), length);
        paula.WriteRegister((ushort)(baseOffset + 6), period);
        paula.WriteRegister((ushort)(baseOffset + 8), volume);
    }

    private static double MeasureHighFrequencyLeftRms(bool filterEnabled)
    {
        byte[] hfRam = [0x7F, 0x81, 0x7F, 0x81];
        var paula = new AmigaPaulaAudio();
        paula.Attach(addr => hfRam[addr & 3], static (_, _) => { });
        paula.SetFilterEnabled(filterEnabled);
        ConfigureChannel(paula, 0, 0, 2, 113, 64);
        paula.SetControl(0x0201, 0);
        AdvanceSampleAccurate(paula, AmigaProfile.All[0].CpuClockHz / 10);

        var stereo = new short[8192];
        var frames = paula.ReadStereoSamples(stereo);
        var left = new short[frames];
        for (var i = 0; i < frames; i++) left[i] = stereo[i * 2];
        return AudioAnalysis.Rms(left);
    }

    private static void AdvanceSampleAccurate(AmigaPaulaAudio paula, long totalCycles)
    {
        const long step = 160;
        var remaining = totalCycles;
        while (remaining > 0)
        {
            var chunk = Math.Min(remaining, step);
            paula.Advance(chunk);
            remaining -= chunk;
        }
    }

    private static byte[] CreateWaveforms()
    {
        var ram = new byte[1024];
        for (var i = 0; i < SampleBytes; i++)
        {
            // AUD0: piła
            ram[i] = unchecked((byte)(sbyte)(-120 + (i * 240 / SampleBytes)));
            // AUD1: prostokąt
            ram[ChannelStride + i] = i < SampleBytes / 2 ? (byte)0x64 : unchecked((byte)(sbyte)-100);
            // AUD2: trójkąt
            var tri = i < SampleBytes / 2 ? -112 + (i * 224 / (SampleBytes / 2)) : 112 - ((i - SampleBytes / 2) * 224 / (SampleBytes / 2));
            ram[2 * ChannelStride + i] = unchecked((byte)(sbyte)tri);
            // AUD3: wąski impuls
            ram[3 * ChannelStride + i] = i < SampleBytes / 4 ? (byte)0x70 : unchecked((byte)(sbyte)-32);
        }
        return ram;
    }
}
