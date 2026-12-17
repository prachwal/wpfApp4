using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Machines.MegaDrive;

namespace WpfApp4.Emu.Machines.MegaDrive.Tests;

public sealed class MegaDriveAudioTests
{
    [Fact]
    public void PsgToneProducesNonzeroSamples()
    {
        var psg = new Sn76489Psg();
        psg.Reset();
        psg.Write(0x82); // tone 0 low period bits
        psg.Write(0x00); // tone 0 high bits
        psg.Write(0x90); // tone 0 full volume
        psg.Advance(53_693_175, 53_693_175);
        Span<short> samples = stackalloc short[256];

        int count = psg.ReadSamples(samples);

        Assert.Equal(256, count);
        Assert.Contains(samples.ToArray(), static sample => sample != 0);
    }

    [Theory]
    [InlineData(0x04, 512, true)]   // biały, rate 0
    [InlineData(0x05, 1024, true)]  // biały, rate 1
    [InlineData(0x06, 2048, true)]  // biały, rate 2
    [InlineData(0x00, 512, false)]  // okresowy, rate 0
    public void PsgNoiseShiftsAtTheDatasheetRateWithTheRightFeedback(byte noiseRegister, int clocksPerShift, bool white)
    {
        var psg = new Sn76489Psg();
        psg.Reset();
        psg.Write((byte)(0xE0 | noiseRegister));
        ushort expected = 0x8000;
        for (int shift = 1; shift <= 20; shift++)
        {
            int feedback = white ? (expected & 1) ^ ((expected >> 3) & 1) : expected & 1;
            expected = (ushort)((expected >> 1) | (feedback << 15));
            psg.Advance(clocksPerShift * 15L, 53_693_175);
            Assert.Equal(expected, psg.Capture().NoiseLfsr);
        }
    }

    [Fact]
    public void PsgPeriodicNoiseRepeatsEverySixteenShifts()
    {
        var psg = new Sn76489Psg();
        psg.Reset();
        psg.Write(0xE0);
        psg.Advance(512 * 15L * 16, 53_693_175);

        Assert.Equal((ushort)0x8000, psg.Capture().NoiseLfsr);
    }

    [Fact]
    public void Ym2612BusyTimersAndDacAreVisibleInStatusAndSamples()
    {
        var ym = new Ym2612();
        ym.WriteAddress(0, 0x24); ym.WriteData(0, 0xFF);
        ym.WriteAddress(0, 0x25); ym.WriteData(0, 0x03); // timer A period 1
        ym.WriteAddress(0, 0x26); ym.WriteData(0, 0xFF); // timer B period 1
        ym.WriteAddress(0, 0x27); ym.WriteData(0, 0x0F); // start A/B, enable both flags
        Assert.True((ym.ReadStatus() & 0x80) != 0);
        ym.Advance(144, 7_670_454); // Timer A: 144 taktów na krok
        Assert.Equal(0x01, ym.ReadStatus() & 0x03);
        ym.Advance(2304 - 144, 7_670_454); // Timer B: 16 × 144 taktów na krok
        Assert.Equal(0x03, ym.ReadStatus() & 0x03);
        ym.WriteAddress(0, 0x27); ym.WriteData(0, 0x1F); // bit 4 kasuje flagę A (bit 5 kasowałby flagę B)
        Assert.Equal(0x02, ym.ReadStatus() & 0x03);
        ym.Advance(32, 7_670_454);
        Assert.Equal(0, ym.ReadStatus() & 0x80);

        ym.Reset();
        ym.WriteAddress(0, 0x2A); ym.WriteData(0, 0xD0);
        ym.WriteAddress(0, 0x2B); ym.WriteData(0, 0x80);
        ym.Advance(174, 7_670_454);
        Span<short> samples = stackalloc short[1];
        Assert.Equal(1, ym.ReadSamples(samples));
        Assert.NotEqual((short)0, samples[0]);
    }

    private static void Write(Ym2612 ym, int address, int value) { ym.WriteAddress(0, (byte)address); ym.WriteData(0, (byte)value); }

    /// <summary>Kanał 1 z fnum 644 i blokiem 4 (C4, ok. 261,7 Hz); klucz tylko na wskazanych operatorach (0–3), reszta ma obwiednię 0.</summary>
    private static short[] RenderOperators(int algorithm, int feedback, int[] keyedOperators, int samples = 4410)
    {
        var ym = new Ym2612();
        Write(ym, 0xA4, 0x22);
        Write(ym, 0xA0, 0x84);
        foreach (int slot in new[] { 0, 4, 8, 12 })
        {
            Write(ym, 0x30 + slot, 0x01); // MUL = 1
            Write(ym, 0x40 + slot, 0x00); // TL = 0
            Write(ym, 0x50 + slot, 0x1F); // AR = 31
        }
        Write(ym, 0xB0, (feedback << 3) | algorithm);
        Write(ym, 0xB4, 0xC0);
        int key = 0;
        foreach (int op in keyedOperators) key |= 0x10 << op;
        Write(ym, 0x28, key);
        ym.Advance((long)samples * 7_670_454 / 44_100 + 1, 7_670_454);
        var buffer = new short[samples];
        int count = ym.ReadSamples(buffer);
        return buffer[..count];
    }

    [Theory]
    [InlineData(0, "3")]
    [InlineData(1, "3")]
    [InlineData(2, "3")]
    [InlineData(3, "3")]
    [InlineData(4, "13")]
    [InlineData(5, "123")]
    [InlineData(6, "123")]
    [InlineData(7, "0123")]
    public void Ym2612OnlyTheCarriersOfTheAlgorithmAreAudible(int algorithm, string carriers)
    {
        for (int op = 0; op < 4; op++)
        {
            short[] samples = RenderOperators(algorithm, 0, [op], 1000);

            Assert.Equal(carriers.Contains((char)('0' + op)), samples.Any(static s => Math.Abs(s) > 50));
        }
    }

    [Theory]
    [InlineData(0, "23")]
    [InlineData(1, "23")]
    [InlineData(2, "03 23")]
    [InlineData(3, "13 23")]
    [InlineData(4, "01 23")]
    [InlineData(5, "01 02 03")]
    [InlineData(6, "01")]
    [InlineData(7, "")]
    public void Ym2612ModulationEdgesToCarriersFollowTheAlgorithm(int algorithm, string edges)
    {
        string[] expected = edges.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int[] carriers = algorithm switch { < 4 => [3], 4 => [1, 3], < 7 => [1, 2, 3], _ => [0, 1, 2, 3] };
        for (int modulator = 0; modulator < 4; modulator++)
            foreach (int carrier in carriers)
            {
                if (modulator == carrier || carriers.Contains(modulator)) continue; // sama obecność drugiego nośnika zmienia sumę
                short[] alone = RenderOperators(algorithm, 0, [carrier], 1000);
                short[] withModulator = RenderOperators(algorithm, 0, [modulator, carrier], 1000);

                Assert.Equal(expected.Contains($"{modulator}{carrier}"), !alone.SequenceEqual(withModulator));
            }
    }

    [Fact]
    public void Ym2612TotalLevelStepIsThreeQuartersOfADecibel()
    {
        static int Peak(Ym2612 ym) { var b = new short[200]; ym.Advance(200L * 7_670_454 / 44_100 + 1, 7_670_454); int n = ym.ReadSamples(b); return b[..n].Max(static s => Math.Abs((int)s)); }
        static Ym2612 Voice(int tl)
        {
            var ym = new Ym2612();
            Write(ym, 0xA4, 0x22); Write(ym, 0xA0, 0x84); Write(ym, 0x30, 1); Write(ym, 0x40, tl); Write(ym, 0x50, 0x1F);
            Write(ym, 0xB0, 7); Write(ym, 0xB4, 0xC0); Write(ym, 0x28, 0x10);
            return ym;
        }

        double ratio = (double)Peak(Voice(16)) / Peak(Voice(0)); // 16 kroków × 0,75 dB = −12 dB ≈ 0,251

        Assert.InRange(ratio, 0.24, 0.26);
    }

    [Fact]
    public void Ym2612FeedbackChangesOperatorOneOutputAndPitchFollowsTheFormula()
    {
        short[] plain = RenderOperators(7, 0, [0], 1000);
        short[] fed = RenderOperators(7, 7, [0], 1000);
        Assert.False(plain.SequenceEqual(fed));

        short[] tone = RenderOperators(7, 0, [0], 8000); // 0,18 s; fnum 644, blok 4: 644 × 16 × 7 670 454 / (144 × 2^21) ≈ 261,7 Hz
        var crossings = new List<int>();
        for (int i = 1; i < tone.Length; i++) if (tone[i - 1] < 0 && tone[i] >= 0) crossings.Add(i);
        double hertz = (crossings.Count - 1) * 44_100.0 / (crossings[^1] - crossings[0]);

        Assert.InRange(hertz, 259.0, 264.5);
    }

    [Fact]
    public void Z80MemoryWriteTo7F11DrivesPsg()
    {
        var machine = MegaDriveMachine.Create(MegaDriveProfile.All[0]);
        machine.Z80Bus.WriteDirect(0x7F11, 0x82); // tone 0 low period bits
        machine.Z80Bus.WriteDirect(0x7F11, 0x00); // tone 0 high bits
        machine.Z80Bus.WriteDirect(0x7F11, 0x90); // tone 0 full volume
        machine.Bus.Psg.Advance(53_693_175, 53_693_175);
        Span<short> samples = stackalloc short[256];

        int count = machine.Bus.Psg.ReadSamples(samples);

        Assert.Equal(256, count);
        Assert.Contains(samples.ToArray(), static sample => sample != 0);
    }

    [Fact]
    public void Ym2612EnvelopeProgressesThroughAdsrStagesAndRespondsToKeyOnOff()
    {
        static int PeakOf(Ym2612 ym, int sampleCount)
        {
            var buf = new short[sampleCount];
            ym.Advance((long)sampleCount * 7_670_454 / 44_100 + 1, 7_670_454);
            int n = ym.ReadSamples(buf);
            return n == 0 ? 0 : buf[..n].Max(static s => Math.Abs((int)s));
        }

        // 1) AR = 0 produces silence on key-on
        var silent = new Ym2612();
        Write(silent, 0xA4, 0x22); Write(silent, 0xA0, 0x84);
        Write(silent, 0x30, 0x01); Write(silent, 0x40, 0x00); Write(silent, 0x50, 0x00); // AR = 0
        Write(silent, 0xB0, 0x07); Write(silent, 0xB4, 0xC0); Write(silent, 0x28, 0x10);
        Assert.Equal(0, PeakOf(silent, 500));

        // 2) Attack -> Decay 1 (to SL = 2 -> ~-6 dB = 0.5x) -> Sustain (D2R = 0 holds steady) -> Key-off Release (RR = 15 decays to 0)
        var ym = new Ym2612();
        Write(ym, 0xA4, 0x22); Write(ym, 0xA0, 0x84);
        Write(ym, 0x30, 0x01); // MUL = 1
        Write(ym, 0x40, 0x00); // TL = 0
        Write(ym, 0x50, 0x1F); // AR = 31 (instant attack)
        Write(ym, 0x60, 0x14); // D1R = 20 (decays to SL well after initial attack peak, before 1000 samples)
        Write(ym, 0x70, 0x00); // D2R = 0 (hold sustain level)
        Write(ym, 0x80, 0x2F); // SL = 2 (-6 dB), RR = 15 (fast release)
        Write(ym, 0xB0, 0x07); // Alg 7 (op 0 is carrier)
        Write(ym, 0xB4, 0xC0); // L+R
        Write(ym, 0x28, 0x10); // Key on op 0

        int attackPeak = PeakOf(ym, 100);
        Assert.InRange(attackPeak, 3400, 4200); // near full scale 4096 at TL=0, env=1.0

        // Advance past Decay 1 into Sustain (stage 3)
        _ = PeakOf(ym, 1000);
        Ym2612Snapshot sustainSnap = ym.Capture();
        Assert.Equal((byte)3, sustainSnap.EnvelopeStage[0]);
        Assert.InRange(sustainSnap.Envelope[0], 0.48f, 0.52f); // 10^(-6/20) ≈ 0.501

        // Sustain holds steady while D2R == 0
        int sustainPeak = PeakOf(ym, 1000);
        Assert.InRange(sustainPeak, 1800, 2200);

        // Key-off enters Release (stage 4) and decays to Idle (stage 0)
        Write(ym, 0x28, 0x00);
        Assert.Equal((byte)4, ym.Capture().EnvelopeStage[0]);
        _ = PeakOf(ym, 1000);
        Ym2612Snapshot releasedSnap = ym.Capture();
        Assert.Equal((byte)0, releasedSnap.EnvelopeStage[0]);
        Assert.Equal(0f, releasedSnap.Envelope[0]);
        Assert.Equal(0, PeakOf(ym, 200));

        // Re-key-on restarts envelope from Attack
        Write(ym, 0x28, 0x10);
        Assert.True(ym.Capture().KeyOn[0]);
        Assert.InRange(PeakOf(ym, 100), 3400, 4200);
    }

    [Fact]
    public void Ym2612SlowerAttackRateRampsUpGradually()
    {
        var ym = new Ym2612();
        Write(ym, 0xA4, 0x22); Write(ym, 0xA0, 0x84);
        Write(ym, 0x30, 0x01); Write(ym, 0x40, 0x00);
        Write(ym, 0x50, 0x18); // AR = 24 (~630 samples to peak)
        Write(ym, 0x60, 0x00); Write(ym, 0x70, 0x00); Write(ym, 0x80, 0x4F); // SL = 4 (-12 dB), D1R = 0 holds in stage 2 after peak
        Write(ym, 0xB0, 0x07); Write(ym, 0xB4, 0xC0);
        Write(ym, 0x28, 0x10);

        ym.Advance(100L * 7_670_454 / 44_100 + 1, 7_670_454);
        Ym2612Snapshot early = ym.Capture();
        Assert.Equal((byte)1, early.EnvelopeStage[0]);
        Assert.InRange(early.Envelope[0], 0.05f, 0.5f);

        ym.Advance(1000L * 7_670_454 / 44_100 + 1, 7_670_454);
        Ym2612Snapshot peaked = ym.Capture();
        Assert.Equal((byte)2, peaked.EnvelopeStage[0]);
        Assert.Equal(1f, peaked.Envelope[0]);
    }
}
