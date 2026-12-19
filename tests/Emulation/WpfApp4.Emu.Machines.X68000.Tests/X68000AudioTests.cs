using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000AudioTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 16)]
    [InlineData(2, 8)]
    [InlineData(3, 24)]
    public void OpmKeyOnBitsSelectTheCorrespondingRegisterBank(int keyBit, int bankOffset)
    {
        X68000Opm opm = new();
        opm.WriteAddress(0x08);
        opm.WriteData((byte)((8 << keyBit) | 5));
        var state = opm.Capture();
        for (int bank = 0; bank < 4; bank++)
            Assert.Equal(bank * 8 == bankOffset ? 1 : 0, state.EnvelopeStages![5 + bank * 8]);
        opm.WriteData(5);
        Assert.Equal(4, opm.Capture().EnvelopeStages![5 + bankOffset]);
    }

    [Theory]
    [InlineData(0x07, false, false)]
    [InlineData(0x47, true, false)]
    [InlineData(0x87, false, true)]
    [InlineData(0xC7, true, true)]
    public void OpmRoutesChannelsAndRestoresQueuedStereo(int routing, bool left, bool right)
    {
        X68000Opm opm = new();
        static void Write(X68000Opm device, byte register, byte value)
        { device.WriteAddress(register); device.WriteData(value); }
        Write(opm, 0x20, (byte)routing); Write(opm, 0x28, 0x49);
        for (int slot = 0; slot < 4; slot++) Write(opm, (byte)(0x80 + slot * 8), 31);
        Write(opm, 0x08, 0x78);
        opm.Advance(100_000);
        X68000Opm restored = new(); restored.Restore(opm.Capture());
        short[] samples = new short[256], replay = new short[256];
        Assert.Equal(128, opm.ReadStereoSamples(samples));
        Assert.Equal(128, restored.ReadStereoSamples(replay));
        Assert.Equal(samples, replay);
        Assert.Equal(left, samples.Where((_, i) => (i & 1) == 0).Any(s => s != 0));
        Assert.Equal(right, samples.Where((_, i) => (i & 1) != 0).Any(s => s != 0));
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(1, false, true)]
    [InlineData(2, true, false)]
    [InlineData(3, false, false)]
    public void AdpcmRoutesQueuedSamplesAndRestoresPan(int pan, bool left, bool right)
    {
        X68000Bus bus = CreateBus();
        bus.Write(0xE9A005, (byte)(8 | pan));
        bus.Write(0xE92003, 0x77); bus.Write(0xE92001, 2);
        bus.Advance(100_000);
        bus.Write(0xE9A005, 0x0B); // Queued samples retain their original routing.
        X68000Bus restored = CreateBus(); restored.Restore(bus.Capture());
        short[] samples = new short[256], replay = new short[256];
        Assert.Equal(128, bus.ReadStereoSamples(samples));
        Assert.Equal(128, restored.ReadStereoSamples(replay));
        Assert.Equal(samples, replay);
        Assert.Equal(left, samples.Where((_, i) => (i & 1) == 0).Any(s => s != 0));
        Assert.Equal(right, samples.Where((_, i) => (i & 1) != 0).Any(s => s != 0));
    }

    [Fact]
    public void OpmZeroSustainLevelEntersSustainEvenWithZeroDecayRate()
    {
        X68000Opm opm = new();
        static void Write(X68000Opm device, byte register, byte value)
        { device.WriteAddress(register); device.WriteData(value); }
        Write(opm, 0x28, 0x49); Write(opm, 0xC0, 4); Write(opm, 0x08, 8);
        var state = opm.Capture();
        state.Envelopes![0] = 0; state.EnvelopeStages![0] = 2;
        opm.Restore(state); opm.Advance(227);
        var after = opm.Capture();
        Assert.Equal(3, after.EnvelopeStages![0]);
        Assert.True(after.Envelopes![0] > 0);
    }

    [Fact]
    public void OpmKeyScalingChangesEnvelopeRate()
    {
        static int Envelope(byte key, byte scaling)
        {
            X68000Opm opm = new();
            static void Write(X68000Opm device, byte register, byte value)
            { device.WriteAddress(register); device.WriteData(value); }
            Write(opm, 0x28, key); Write(opm, 0x80, (byte)(scaling << 6));
            Write(opm, 0xA0, 4); Write(opm, 0xE0, 0xF0); Write(opm, 0x08, 8);
            var state = opm.Capture();
            state.Envelopes![0] = 512; state.EnvelopeStages![0] = 2;
            opm.Restore(state); opm.Advance(227);
            return opm.Capture().Envelopes![0];
        }
        Assert.True(Envelope(0x7F, 3) > Envelope(0x7F, 0));
        Assert.True(Envelope(0x7F, 3) > Envelope(0x00, 3));
    }

    [Theory]
    [InlineData(1, 32)]
    [InlineData(14, 448)]
    [InlineData(15, 992)]
    public void OpmSustainLevelUsesTheHardwareAttenuation(int level, int threshold)
    {
        X68000Opm opm = new();
        static void Write(X68000Opm device, byte register, byte value)
        { device.WriteAddress(register); device.WriteData(value); }
        Write(opm, 0x28, 0x49); Write(opm, 0xA0, 4); Write(opm, 0xE0, (byte)(level << 4)); Write(opm, 0x08, 8);
        var state = opm.Capture();
        state.Envelopes![0] = threshold - 2;
        state.EnvelopeStages![0] = 2;
        opm.Restore(state);
        opm.Advance(227);
        Assert.Equal(2, opm.Capture().EnvelopeStages![0]);
        opm.Advance(227);
        var after = opm.Capture();
        Assert.Equal(threshold, after.Envelopes![0]);
        Assert.Equal(3, after.EnvelopeStages![0]);
    }

    [Fact]
    public void OpmTotalLevelUsesLogarithmicAttenuation()
    {
        static int Peak(byte level)
        {
            X68000Opm opm = new();
            static void Write(X68000Opm device, byte register, byte value)
            { device.WriteAddress(register); device.WriteData(value); }
            Write(opm, 0x20, 0xC7); Write(opm, 0x28, 0x49); Write(opm, 0x60, level); Write(opm, 0x08, 8);
            var state = opm.Capture();
            state.OperatorPhases![0] = 0x40000000;
            state.Envelopes![0] = 0;
            state.EnvelopeStages![0] = 2;
            opm.Restore(state);
            opm.Advance(227);
            Span<short> sample = stackalloc short[1];
            Assert.Equal(1, opm.ReadSamples(sample));
            return sample[0];
        }
        int full = Peak(0), half = Peak(8);
        Assert.True(full > 0);
        Assert.InRange(Math.Abs(full - half * 2), 0, 4);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 4)]
    [InlineData(3, 10)]
    [InlineData(4, 23)]
    [InlineData(5, 46)]
    [InlineData(6, 190)]
    [InlineData(7, 381)]
    public void OpmPmSensitivityUsesSignedShiftedLfo(int sensitivity, int cents)
    {
        X68000Opm opm = new();
        static void Write(X68000Opm device, byte register, byte value)
        { device.WriteAddress(register); device.WriteData(value); }
        Write(opm, 0x28, 0x49); Write(opm, 0x40, 1); Write(opm, 0x38, (byte)(sensitivity << 4));
        Write(opm, 0x19, 0xFF); Write(opm, 0x1B, 2); Write(opm, 0x08, 8);
        var state = opm.Capture();
        opm.Restore(state with { LfoCounter = 96u << 22 });
        opm.Advance(227);
        uint ratio = (uint)Math.Round(65536 * Math.Pow(2, cents / 1200.0));
        uint expected = (uint)(((ulong)state.PhaseSteps[0] * ratio) >> 16);
        Assert.Equal(expected, opm.Capture().OperatorPhases![0]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 0)]
    [InlineData(5, -1)]
    [InlineData(6, -1)]
    [InlineData(7, -1)]
    public void OpmDetuneCodesShiftPhaseInTheExpectedDirection(int code, int direction)
    {
        static uint Step(int detune)
        {
            X68000Opm opm = new();
            static void Write(X68000Opm device, byte register, byte value)
            { device.WriteAddress(register); device.WriteData(value); }
            Write(opm, 0x28, 0x49); Write(opm, 0x40, (byte)((detune << 4) | 1)); Write(opm, 0x08, 8);
            opm.Advance(227);
            return opm.Capture().OperatorPhases![0];
        }
        Assert.Equal(direction, Step(code).CompareTo(Step(0)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(32, 65)]
    [InlineData(64, 126)]
    [InlineData(96, 62)]
    [InlineData(128, -1)]
    [InlineData(160, -65)]
    [InlineData(192, -128)]
    [InlineData(224, -64)]
    public void TriangleLfoUsesSignedPhaseModulation(int phase, int rawPm)
    {
        static void Write(X68000Opm device, byte register, byte value)
        { device.WriteAddress(register); device.WriteData(value); }
        X68000Opm opm = new();
        Write(opm, 0x28, 0x49); Write(opm, 0x38, 0x70);
        Write(opm, 0x19, 0xFF); Write(opm, 0x1B, 2); Write(opm, 0x08, 0x78);
        var state = opm.Capture();
        opm.Restore(state with { LfoCounter = (uint)phase << 22 });
        opm.Advance(227); // One output sample.
        int pm = rawPm * 127 >> 7;
        int cents = (pm << 2) * 100 / 64;
        uint ratio = (uint)Math.Round(65536 * Math.Pow(2, cents / 1200.0));
        uint tuned = (uint)Math.Min(uint.MaxValue, ((ulong)state.PhaseSteps[0] * ratio) >> 16);
        Assert.Equal(tuned / 2, opm.Capture().OperatorPhases![0]);
    }

    [Theory]
    [InlineData(true, 320, 160, 1)]
    [InlineData(false, 5120, 2560, 2)]
    public void OpmTimerUsesLatchedPeriodUntilReload(bool timerA, int firstPeriod, int nextPeriod, int flag)
    {
        static void Write(X68000Opm opm, byte register, byte value)
        { opm.WriteAddress(register); opm.WriteData(value); }
        X68000Opm opm = new();
        if (timerA)
        {
            Write(opm, 0x10, 0xFF); Write(opm, 0x11, 2);
        }
        else Write(opm, 0x12, 0xFE);
        Write(opm, 0x14, timerA ? (byte)5 : (byte)10);
        Write(opm, timerA ? (byte)0x11 : (byte)0x12, timerA ? (byte)3 : (byte)0xFF);
        X68000Opm restored = new();
        restored.Restore(opm.Capture());
        foreach (X68000Opm device in new[] { opm, restored })
        {
            device.Advance(firstPeriod - 1);
            Assert.Equal(0, device.ReadStatus() & flag);
            device.Advance(1);
            Assert.Equal(flag, device.ReadStatus() & flag);
            Write(device, 0x14, timerA ? (byte)0x15 : (byte)0x2A);
            device.Advance(nextPeriod - 1);
            Assert.Equal(0, device.ReadStatus() & flag);
            device.Advance(1);
            Assert.Equal(flag, device.ReadStatus() & flag);
        }
    }

    [Fact]
    public void OpmBusyLastsSixtyFourChipClocksAndSurvivesRestore()
    {
        X68000Opm opm = new();
        opm.WriteAddress(0x20);
        Assert.Equal(0, opm.ReadStatus() & 0x80);
        opm.WriteData(0xC7);
        Assert.Equal(0x80, opm.ReadStatus() & 0x80);
        opm.Advance(159);
        Assert.Equal(0x80, opm.ReadStatus() & 0x80);
        X68000Opm restored = new();
        restored.Restore(opm.Capture());
        restored.Advance(1);
        Assert.Equal(0, restored.ReadStatus() & 0x80);
        opm.WriteData(0xC7);
        opm.Advance(159);
        Assert.Equal(0x80, opm.ReadStatus() & 0x80);
        opm.Reset();
        Assert.Equal(0, opm.ReadStatus());
    }

    [Fact]
    public void OpmResetEnablesBothOutputRoutes()
    {
        X68000Opm opm = new();
        Assert.All(opm.Capture().Registers.Skip(0x20).Take(8), value => Assert.Equal(0xC0, value));
        opm.WriteAddress(0x20); opm.WriteData(0);
        opm.Reset();
        Assert.All(opm.Capture().Registers.Skip(0x20).Take(8), value => Assert.Equal(0xC0, value));
    }

    [Fact]
    public void OpmPitchScalesFromYamahaReferenceClock()
    {
        X68000Opm opm = new();
        opm.WriteAddress(0x28); opm.WriteData(0x4A);
        double frequency = opm.Capture().PhaseSteps[0] * (double)X68000Opm.SampleRate / uint.MaxValue;
        // Yamaha's programming guide gives 440 Hz at 3.579545 MHz for KC=4A, MUL=1.
        Assert.InRange(frequency, 440.0 * 4_000_000 / 3_579_545 - 0.1, 440.0 * 4_000_000 / 3_579_545 + 0.1);
    }

    [Fact]
    public void KeyOnUsesResetPitchWhenKeyCodeWasNeverWritten()
    {
        static X68000Opm Tone(bool writeKeyCode)
        {
            X68000Opm opm = new();
            static void Write(X68000Opm device, byte register, byte value)
            { device.WriteAddress(register); device.WriteData(value); }
            Write(opm, 0x20, 0xC7);
            if (writeKeyCode) Write(opm, 0x28, 0);
            for (int slot = 0; slot < 4; slot++) Write(opm, (byte)(0x80 + slot * 8), 31);
            Write(opm, 0x08, 0x78);
            return opm;
        }

        X68000Opm resetPitch = Tone(false), writtenPitch = Tone(true);
        resetPitch.Advance(100_000); writtenPitch.Advance(100_000);
        short[] actual = new short[128], expected = new short[128];
        Assert.Equal(128, resetPitch.ReadSamples(actual));
        Assert.Equal(128, writtenPitch.ReadSamples(expected));
        Assert.Contains(expected, sample => sample != 0);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void MutedOpmChannelContinuesRunningWhenOutputIsDisabled()
    {
        static void Write(X68000Opm opm, byte register, byte value)
        { opm.WriteAddress(register); opm.WriteData(value); }
        static X68000Opm Tone(byte routing)
        {
            X68000Opm opm = new();
            Write(opm, 0x20, routing); Write(opm, 0x28, 0x49);
            for (int slot = 0; slot < 4; slot++) Write(opm, (byte)(0x80 + slot * 8), 31);
            Write(opm, 0x08, 0x78);
            return opm;
        }
        X68000Opm audible = Tone(0xC7), muted = Tone(0x07);
        audible.Advance(100_000); muted.Advance(100_000);
        short[] original = new short[512], silent = new short[512];
        int count = audible.ReadSamples(original);
        Assert.Equal(count, muted.ReadSamples(silent));
        Assert.Contains(original, sample => sample != 0);
        Assert.All(silent, sample => Assert.Equal(0, sample));
        Write(muted, 0x20, 0xC7);
        audible.Advance(10_000); muted.Advance(10_000);
        Array.Clear(original); Array.Clear(silent);
        Assert.Equal(audible.ReadSamples(original), muted.ReadSamples(silent));
        Assert.Equal(original, silent);
    }

    [Fact]
    public void OpmKeyCodeGapsRepeatTheFollowingNote()
    {
        X68000Opm opm = new();
        uint Step(byte key)
        {
            opm.WriteAddress(0x28); opm.WriteData(key);
            return opm.Capture().PhaseSteps[0];
        }
        Assert.Equal(Step(0x43), Step(0x44));
        Assert.Equal(Step(0x47), Step(0x48));
        Assert.Equal(Step(0x4B), Step(0x4C));
        Assert.Equal(Step(0x4F), Step(0x50));
        Assert.True(Step(0x42) < Step(0x43));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpmModulationChangesOutputAndRestoresDeterministically(bool noise)
    {
        static void Write(X68000Opm opm, byte register, byte value)
        { opm.WriteAddress(register); opm.WriteData(value); }
        static X68000Opm Tone(bool noise)
        {
            X68000Opm opm = new();
            int channel = noise ? 7 : 0;
            Write(opm, (byte)(0x20 + channel), 0xC7);
            Write(opm, (byte)(0x28 + channel), 0x49);
            for (int slot = 0; slot < 4; slot++) Write(opm, (byte)(0x80 + slot * 8 + channel), 31);
            Write(opm, 0x08, (byte)(0x78 | channel));
            return opm;
        }
        X68000Opm plain = Tone(noise), modulated = Tone(noise);
        if (noise) Write(modulated, 0x0F, 0x9F);
        else
        {
            Write(modulated, 0x18, 0xFF);
            Write(modulated, 0x19, 0xFF);
            Write(modulated, 0x1B, 1);
            Write(modulated, 0x38, 0x70);
        }
        plain.Advance(100_000);
        modulated.Advance(100_000);
        short[] original = new short[128], changed = new short[128];
        Assert.Equal(128, plain.ReadSamples(original));
        Assert.Equal(128, modulated.ReadSamples(changed));
        Assert.False(original.AsSpan().SequenceEqual(changed));
        X68000OpmSnapshot snapshot = modulated.Capture();
        modulated.Advance(100_000);
        Assert.Equal(128, modulated.ReadSamples(original));
        X68000Opm restored = new();
        restored.Restore(snapshot);
        restored.Advance(100_000);
        Assert.Equal(128, restored.ReadSamples(changed));
        Assert.Equal(original, changed);
    }

    [Fact]
    public void TimerAInterruptReachesMfpAndClearsOnRegisterWrite()
    {
        X68000Bus bus = CreateBus();
        bus.Mfp.Write(1, 0); bus.Mfp.Write(4, 8); bus.Mfp.Write(10, 8);
        WriteOpm(bus, 0x10, 0xFF); WriteOpm(bus, 0x11, 3); WriteOpm(bus, 0x14, 5);
        bus.Advance(160);
        Assert.Equal(1, bus.Read(0xE90001) & 1);
        Assert.Equal(0, bus.Mfp.GpipInput & 8);
        Assert.Equal(6, bus.InterruptLevel);
        WriteOpm(bus, 0x14, 0x10);
        Assert.Equal(0, bus.Read(0xE90001) & 1);
        Assert.NotEqual(0, bus.Mfp.GpipInput & 8);
    }

    [Fact]
    public void AdpcmRequestsDmaOnDecoderClockBetweenOutputSamples()
    {
        X68000Bus bus = CreateBus();
        bus.Write(0x20000, 0x77);
        bus.Write(0xE9A005, 0x08); // 8 MHz / 512: 640 CPU cycles per nibble.
        const uint dma = 0xE840C0;
        bus.Write(dma + 5, 2); bus.Write(dma + 6, 4);
        bus.Write(dma + 10, 0); bus.Write(dma + 11, 2);
        bus.Write(dma + 13, 2); bus.Write(dma + 7, 0x88);
        bus.Write(0xE92001, 2);
        bus.Advance(639);
        Assert.Equal(2, bus.Read(dma + 11));
        bus.Advance(1);
        Assert.Equal(1, bus.Read(dma + 11));
        bus.Advance(639);
        Assert.Equal(1, bus.Read(dma + 11));
        bus.Advance(1);
        Assert.Equal(1, bus.Read(dma + 11)); // Second nibble uses the same byte.
        bus.Advance(640);
        Assert.Equal(0, bus.Read(dma + 11));
    }

    [Fact]
    public void AdpcmRateChangePreservesDecoderPeriodFraction()
    {
        X68000Bus bus = CreateBus();
        bus.Write(0xE9A005, 0x00); // 1280 cycles per nibble.
        bus.Write(0xE92003, 0x77); bus.Write(0xE92001, 2);
        bus.Advance(640);
        bus.Write(0xE9A005, 0x08); // Half of the new 640-cycle period remains.
        bus.Advance(319);
        Assert.Equal(-2, bus.Adpcm.Capture().Signal);
        var state = bus.Capture();
        bus.Advance(1);
        Assert.Equal(28, bus.Adpcm.Capture().Signal);
        X68000Bus restored = CreateBus(); restored.Restore(state); restored.Advance(1);
        Assert.Equal(bus.Adpcm.Capture().Signal, restored.Adpcm.Capture().Signal);
    }

    [Fact]
    public void AdpcmClockIsIndependentOfAdvanceBatchSize()
    {
        X68000Bus batched = CreateBus(), stepped = CreateBus();
        foreach (X68000Bus bus in new[] { batched, stepped })
        {
            bus.Write(0xE9A005, 8);
            bus.Write(0xE92003, 0x37); bus.Write(0xE92001, 2);
        }
        batched.Adpcm.Advance(100_000);
        for (int i = 0; i < 100_000; i++) stepped.Adpcm.Advance(1);
        var a = batched.Adpcm.Capture(); var b = stepped.Adpcm.Capture();
        Assert.Equal(a.DecodePhase, b.DecodePhase);
        Assert.Equal(a.Signal, b.Signal); Assert.Equal(a.Step, b.Step);
        Assert.Equal(a.SamplePhase, b.SamplePhase); Assert.Equal(a.Samples, b.Samples);
    }

    [Fact]
    public void AdpcmDmaProducesAudioAndRestoresPlaybackPhase()
    {
        X68000Bus bus = CreateBus();
        bus.Write(0x20000, 0x77); bus.Write(0x20001, 0x88);
        bus.Write(0xE9A005, 0x08); // fastest rate, both channels
        uint dma = 0xE840C0;
        bus.Write(dma + 5, 2); bus.Write(dma + 6, 4);
        bus.Write(dma + 10, 0); bus.Write(dma + 11, 2);
        bus.Write(dma + 13, 2);
        bus.Write(dma + 7, 0x88);
        bus.Write(0xE92001, 2);
        bus.Advance(1000);
        X68000BusSnapshot snapshot = bus.Capture();
        bus.Advance(10000);
        short[] expected = new short[32]; Assert.Equal(32, bus.ReadAudioSamples(expected));
        Assert.Contains(expected, sample => sample != 0);
        Assert.Equal(3, bus.InterruptLevel);
        X68000Bus restored = CreateBus(); restored.Restore(snapshot); restored.Advance(10000);
        short[] actual = new short[32]; Assert.Equal(32, restored.ReadAudioSamples(actual));
        Assert.Equal(expected, actual);
        restored.Write(0xE92001, 1); Assert.Equal(0x80, restored.Read(0xE92001));
    }

    private static void WriteOpm(X68000Bus bus, byte register, byte value)
    { bus.Write(0xE90001, register); bus.Write(0xE90003, value); }
    private static X68000Bus CreateBus() => new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
}
