using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// 2A03 APU without DMC: length counters, pulse, sweep, triangle, noise, frame counter and mixer.
/// Reference: nesdev wiki "APU", "APU Frame Counter", "APU Pulse", "APU Sweep", "APU Triangle", "APU Noise", "APU Mixer",
/// "APU Length Counter", "APU Envelope". The APU is driven here one CPU cycle at a time with <see cref="Apu2A03.ClockCpuCycle"/>;
/// a register write happens after the tick of its own cycle (the bus runs the APU to the access first).
/// </summary>
public sealed class ApuTests
{
    private static readonly int[] ExpectedLengthTable =
        [10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14, 12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30];

    private static Apu2A03 Create(NesRegionTiming? timing = null, INesMapper? mapper = null) =>
        new(timing ?? NesRegionTiming.Ntsc, mapper ?? NesMapperFactory.Create(
            new NesCartridge(0, 0, new byte[16 * 1024], [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0)));

    private static void Cycles(Apu2A03 apu, int count)
    {
        for (int i = 0; i < count; i++)
        {
            apu.ClockCpuCycle();
        }
    }

    /// <summary>Settles the power-up sequence and the first frame counter write, so the counter runs from a known state.</summary>
    private static Apu2A03 CreateRunning(byte frameCounter = 0x00)
    {
        var apu = Create();
        Cycles(apu, 10);
        apu.WriteRegister(0x4017, frameCounter);
        Cycles(apu, 4);
        return apu;
    }

    private static void StartPulse1(Apu2A03 apu, byte control, int period, int lengthIndex = 1)
    {
        apu.WriteRegister(0x4015, 0x01);
        apu.WriteRegister(0x4000, control);
        apu.WriteRegister(0x4002, (byte)period);
        apu.WriteRegister(0x4003, (byte)(((period >> 8) & 7) | (lengthIndex << 3)));
    }

    [Fact]
    public void Length_Table_Matches_Nesdev()
    {
        Assert.Equal(ExpectedLengthTable.Length, ApuTables.LengthTable.Length);
        for (int i = 0; i < ExpectedLengthTable.Length; i++)
        {
            Assert.Equal(ExpectedLengthTable[i], ApuTables.LengthTable[i]);
        }

        // Every entry loads through $4003 (the load shows after the end of the cycle).
        var apu = Create();
        apu.WriteRegister(0x4015, 0x01);
        for (int i = 0; i < ExpectedLengthTable.Length; i++)
        {
            apu.WriteRegister(0x4003, (byte)(i << 3));
            apu.ClockCpuCycle();
            Assert.Equal(ExpectedLengthTable[i], apu.Pulse1.LengthCounter);
        }
    }

    [Fact]
    public void Pulse_Duty_Sequences_Match_For_All_Four_Duties()
    {
        string[] patterns = ["01000000", "01100000", "01111000", "10011111"];
        for (int duty = 0; duty < 4; duty++)
        {
            for (int step = 0; step < 8; step++)
            {
                Assert.Equal(patterns[duty][step] - '0', ApuTables.DutySequences[(duty * 8) + step]);
            }

            // Constant volume 15, halt, period 8: the sequencer starts at step 0 after the $4003 write and then counts 7, 6, ... 1.
            var apu = Create();
            StartPulse1(apu, (byte)((duty << 6) | 0x3F), 8);
            apu.ClockCpuCycle();
            var seen = new List<int>();
            int lastPosition = -1;
            for (int cycle = 0; cycle < 8 * 18 * 2 && seen.Count < 16; cycle++)
            {
                if (apu.Pulse1.DutyPosition != lastPosition)
                {
                    lastPosition = apu.Pulse1.DutyPosition;
                    seen.Add(apu.Pulse1.Output() > 0 ? 1 : 0);
                }

                apu.ClockCpuCycle();
            }

            int[] expectedOrder = [0, 7, 6, 5, 4, 3, 2, 1];
            Assert.True(seen.Count >= 8);
            for (int i = 0; i < 8; i++)
            {
                Assert.Equal(patterns[duty][expectedOrder[i]] - '0', seen[i]);
            }
        }
    }

    [Fact]
    public void Pulse_Muted_When_Period_Below_8()
    {
        foreach (int period in new[] { 0, 7 })
        {
            var apu = Create();
            StartPulse1(apu, 0xBF, period); // duty 50%, halt, constant volume 15
            int max = 0;
            for (int i = 0; i < 4000; i++)
            {
                apu.ClockCpuCycle();
                max = Math.Max(max, apu.Pulse1.Output());
            }

            Assert.Equal(0, max);
        }

        var audible = Create();
        StartPulse1(audible, 0xBF, 8);
        int audibleMax = 0;
        for (int i = 0; i < 4000; i++)
        {
            audible.ClockCpuCycle();
            audibleMax = Math.Max(audibleMax, audible.Pulse1.Output());
        }

        Assert.Equal(15, audibleMax);
    }

    [Fact]
    public void Pulse_Muted_When_Sweep_Target_Above_7FF_Even_With_Sweep_Disabled()
    {
        var apu = Create();
        StartPulse1(apu, 0xBF, 0x700);
        apu.WriteRegister(0x4001, 0x00); // sweep off, shift 0: target = period + period = $E00
        int max = 0;
        for (int i = 0; i < 20000; i++)
        {
            apu.ClockCpuCycle();
            max = Math.Max(max, apu.Pulse1.Output());
        }

        Assert.Equal(0, max);
    }

    [Fact]
    public void Sweep_Pulse1_Negate_Is_OnesComplement_Pulse2_TwosComplement()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x03);
        foreach (ushort baseAddress in new ushort[] { 0x4000, 0x4004 })
        {
            apu.WriteRegister(baseAddress, 0xBF);
            apu.WriteRegister((ushort)(baseAddress + 1), 0x89); // enabled, divider period 0, negate, shift 1
            apu.WriteRegister((ushort)(baseAddress + 2), 0x00);
            apu.WriteRegister((ushort)(baseAddress + 3), 0x09); // period $100, length 1
        }

        Assert.Equal(0x100, apu.Pulse1.Period);
        Assert.Equal(0x100, apu.Pulse2.Period);

        // $4017 with bit 7 clocks the half frame (sweep) a few cycles later: divider is 0, so the period changes at once.
        apu.WriteRegister(0x4017, 0x80);
        Cycles(apu, 6);

        Assert.Equal(0x100 - 0x80 - 1, apu.Pulse1.Period); // ones' complement: -(shifted) - 1
        Assert.Equal(0x100 - 0x80, apu.Pulse2.Period);     // two's complement: -(shifted)
    }

    [Fact]
    public void Sweep_Pulse1_Add_Raises_The_Period()
    {
        var apu = Create();
        StartPulse1(apu, 0xBF, 0x100);
        apu.WriteRegister(0x4001, 0x82); // enabled, period 0, add, shift 2
        apu.WriteRegister(0x4017, 0x80);
        Cycles(apu, 6);

        Assert.Equal(0x100 + 0x40, apu.Pulse1.Period);
    }

    [Fact]
    public void Triangle_Sequence_Is_15_Down_To_0_Then_0_Up_To_15()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x04);
        apu.WriteRegister(0x4008, 0xFF); // control (halt) and linear reload value 127
        apu.WriteRegister(0x400A, 0x00); // period 0: the sequencer steps every CPU cycle
        apu.WriteRegister(0x400B, 0x08); // length index 1 (254) and the linear counter reload flag
        apu.WriteRegister(0x4017, 0x80); // quarter frame clock loads the linear counter
        Cycles(apu, 6);
        Assert.Equal(127, apu.Triangle.LinearCounter);

        var samples = new List<int>();
        for (int i = 0; i < 100; i++)
        {
            apu.ClockCpuCycle();
            samples.Add(apu.Triangle.Output());
        }

        int[] expected = [15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
        int start = Enumerable.Range(0, samples.Count - 1).First(i => samples[i] == 15 && samples[i + 1] == 14);
        Assert.True(start + 32 <= samples.Count);
        for (int i = 0; i < 32; i++)
        {
            Assert.Equal(expected[i], samples[start + i]);
        }
    }

    [Fact]
    public void Triangle_Holds_Its_Value_When_The_Linear_Counter_Is_Zero()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x04);
        apu.WriteRegister(0x4008, 0x00); // no control, linear reload value 0
        apu.WriteRegister(0x400A, 0x00);
        apu.WriteRegister(0x400B, 0x08);
        apu.WriteRegister(0x4017, 0x80);
        Cycles(apu, 6);

        int before = apu.Triangle.SequencePosition;
        Cycles(apu, 50);

        Assert.Equal(before, apu.Triangle.SequencePosition);
    }

    [Fact]
    public void Noise_Lfsr_Starts_At_1_And_Short_Mode_Taps_Bit6()
    {
        Assert.Equal(1, Create().Noise.ShiftRegister);

        foreach (bool shortMode in new[] { false, true })
        {
            var apu = Create();
            apu.WriteRegister(0x400E, (byte)(shortMode ? 0x80 : 0x00)); // period index 0: a shift every 4 CPU cycles
            int model = 1;
            int shifts = 0;
            for (int cycle = 0; cycle < 4000 && shifts < 200; cycle++)
            {
                apu.ClockCpuCycle();
                if (apu.Noise.ShiftRegister == model)
                {
                    continue;
                }

                int feedback = (model & 1) ^ ((model >> (shortMode ? 6 : 1)) & 1);
                model = (model >> 1) | (feedback << 14);
                Assert.Equal(model, apu.Noise.ShiftRegister);
                shifts++;
            }

            Assert.True(shifts >= 200, $"only {shifts} shifts seen");
        }

        // First step from the initial value: bit 0 xor bit 1 = 1 (long mode), bit 0 xor bit 6 = 1 (short mode): bit 14 is set either way.
        var first = Create();
        first.WriteRegister(0x400E, 0x80);
        while (first.Noise.ShiftRegister == 1)
        {
            first.ClockCpuCycle();
        }

        Assert.Equal(0x4000, first.Noise.ShiftRegister);
    }

    [Fact]
    public void Noise_Period_Tables_Match_Nesdev_For_Ntsc_And_Pal()
    {
        Assert.Equal([4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068], ApuTables.NoisePeriodsNtsc.Select(p => (int)p));
        Assert.Equal([4, 8, 14, 30, 60, 88, 118, 148, 188, 236, 354, 472, 708, 944, 1890, 3778], ApuTables.NoisePeriodsPal.Select(p => (int)p));
    }

    [Fact]
    public void Noise_Output_Is_Zero_While_Shift_Register_Bit0_Is_Set()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x08);
        apu.WriteRegister(0x400C, 0x3F);
        apu.WriteRegister(0x400F, 0x08);
        apu.ClockCpuCycle();

        Assert.Equal(1, apu.Noise.ShiftRegister & 1);
        Assert.Equal(0, apu.Noise.Output());
    }

    [Fact]
    public void Envelope_Decays_From_15_One_Step_Per_Divider_Period()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x01);
        apu.WriteRegister(0x4000, 0x00); // no halt, envelope (not constant), divider period 0
        apu.WriteRegister(0x4003, 0x08);
        apu.WriteRegister(0x4017, 0x80); // quarter frame: starts the envelope (15)
        Cycles(apu, 6);
        Assert.Equal(15, apu.Pulse1.EnvelopeVolume);

        apu.WriteRegister(0x4017, 0x80); // the next quarter frame decays it by one (divider period 0)
        Cycles(apu, 6);
        Assert.Equal(14, apu.Pulse1.EnvelopeVolume);
    }

    [Fact]
    public void Frame_Counter_4Step_Irq_Raised_At_14914_Cycles()
    {
        // 14914 APU cycles = 29828 CPU cycles after the counter restarts, plus the 3 or 4 cycle write delay.
        var apu = Create();
        Cycles(apu, 100);
        apu.WriteRegister(0x4017, 0x00);
        int delay = apu.PendingFrameCounterDelay;
        Assert.InRange(delay, 3, 4);

        int ticks = 0;
        while (!apu.IrqLine && ticks < 40000)
        {
            apu.ClockCpuCycle();
            ticks++;
        }

        Assert.Equal(delay + 29828, ticks);
    }

    [Fact]
    public void Frame_Counter_4Step_Irq_Flag_Is_Set_On_Three_Consecutive_Cycles()
    {
        var apu = CreateRunning();
        while (!apu.IrqLine)
        {
            apu.ClockCpuCycle();
        }

        Assert.Equal(29828, apu.FrameCounterCycle);

        // Reading $4015 clears the flag, but the sequencer sets it again on the next two cycles (29829 and 29830).
        for (int expectedCycle = 29829; expectedCycle <= 29830; expectedCycle++)
        {
            Assert.Equal(0x40, apu.ReadRegister(0x4015) & 0x40);
            Assert.False(apu.IrqLine);
            apu.ClockCpuCycle();
            Assert.Equal(expectedCycle == 29830 ? 0 : expectedCycle, apu.FrameCounterCycle); // the counter wraps in the third cycle
            Assert.True(apu.IrqLine);
        }

        Assert.Equal(0x40, apu.ReadRegister(0x4015) & 0x40);
        apu.ClockCpuCycle();
        Assert.False(apu.IrqLine);
        Assert.Equal(1, apu.FrameCounterCycle);
    }

    [Fact]
    public void Frame_Counter_4Step_Irq_Inhibit_Keeps_The_Flag_Clear()
    {
        var apu = CreateRunning(0x40);
        Cycles(apu, 40000);

        Assert.False(apu.IrqLine);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x40);
    }

    [Fact]
    public void Frame_Counter_5Step_No_Irq()
    {
        var apu = CreateRunning(0x80);
        for (int i = 0; i < 80000; i++)
        {
            apu.ClockCpuCycle();
            Assert.False(apu.IrqLine);
        }
    }

    [Fact]
    public void Write_4017_Resets_After_3_Or_4_Cycles()
    {
        foreach (bool odd in new[] { false, true })
        {
            var apu = Create();
            Cycles(apu, 100);
            if (((apu.CycleCount & 1) != 0) != odd)
            {
                apu.ClockCpuCycle();
            }

            Assert.Equal(odd, (apu.CycleCount & 1) != 0);
            int before = apu.FrameCounterCycle;
            apu.WriteRegister(0x4017, 0x00);

            // Written on an odd cycle (between APU cycles): 4 CPU cycles; on an even one: 3 (nesdev "APU Frame Counter").
            int expectedDelay = odd ? 4 : 3;
            Assert.Equal(expectedDelay, apu.PendingFrameCounterDelay);
            for (int i = 1; i < expectedDelay; i++)
            {
                apu.ClockCpuCycle();
                Assert.Equal(before + i, apu.FrameCounterCycle);
            }

            apu.ClockCpuCycle();
            Assert.Equal(0, apu.FrameCounterCycle);
        }
    }

    [Fact]
    public void Write_4017_With_Bit7_Clocks_Length_Counters_Immediately()
    {
        var apu = Create();
        StartPulse1(apu, 0x00, 0x100, lengthIndex: 1); // length 254, not halted
        apu.ClockCpuCycle();
        int before = apu.Pulse1.LengthCounter;

        apu.WriteRegister(0x4017, 0x00);
        Cycles(apu, 6);
        Assert.Equal(before, apu.Pulse1.LengthCounter);

        apu.WriteRegister(0x4017, 0x80);
        Cycles(apu, 6);
        Assert.Equal(before - 1, apu.Pulse1.LengthCounter);
    }

    [Fact]
    public void Read_4015_Clears_Frame_Irq()
    {
        var apu = CreateRunning();
        Cycles(apu, 29834); // past the three set cycles
        Assert.True(apu.IrqLine);

        Assert.Equal(0x40, apu.ReadRegister(0x4015) & 0x40);
        Assert.False(apu.IrqLine);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x40);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x40);
    }

    [Fact]
    public void Write_4017_With_Inhibit_Clears_The_Frame_Irq_Flag()
    {
        var apu = CreateRunning();
        Cycles(apu, 29834);
        Assert.True(apu.IrqLine);

        apu.WriteRegister(0x4017, 0x40);

        Assert.False(apu.IrqLine);
    }

    [Fact]
    public void Read_4015_Reports_Length_Counters_And_Takes_Bit5_From_The_Open_Bus()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x0F);
        apu.WriteRegister(0x4003, 0x08);
        apu.WriteRegister(0x4007, 0x08);
        apu.WriteRegister(0x400B, 0x08);
        apu.WriteRegister(0x400F, 0x08);
        apu.ClockCpuCycle();

        Assert.Equal(0x0F, apu.ReadRegister(0x4015, 0x00) & 0x1F);
        Assert.Equal(0x20, apu.ReadRegister(0x4015, 0xFF) & 0x20);
        Assert.Equal(0x00, apu.ReadRegister(0x4015, 0x00) & 0x20);

        apu.WriteRegister(0x4015, 0x05); // pulse 2 and noise off: their counters clear at once
        Assert.Equal(0x05, apu.ReadRegister(0x4015, 0x00) & 0x1F);
    }

    [Fact]
    public void Disabled_Channel_Ignores_Length_Load()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x00);
        apu.WriteRegister(0x4003, 0x08);
        apu.ClockCpuCycle();

        Assert.Equal(0, apu.Pulse1.LengthCounter);
    }

    [Fact]
    public void Length_Halt_Write_Applies_After_The_Length_Clock()
    {
        // nesdev "APU Length Counter", blargg 10.len_halt_timing: a halt bit written in the cycle before the clock is applied after it.
        var apu = Create();
        StartPulse1(apu, 0x20, 0x100, lengthIndex: 3); // halted, length 2
        apu.WriteRegister(0x4017, 0x00);
        Cycles(apu, 4);
        while (apu.FrameCounterCycle < 14912)
        {
            apu.ClockCpuCycle();
        }

        apu.WriteRegister(0x4000, 0x00); // unhalt just before the half frame clock at 14913
        apu.ClockCpuCycle();             // the clock still sees the halt bit
        Assert.Equal(2, apu.Pulse1.LengthCounter);
        Assert.False(apu.Pulse1.Halted);  // applied at the end of that cycle
    }

    [Fact]
    public void Reload_During_Length_Clock_Is_Ignored_When_Counter_Is_Not_Zero()
    {
        // blargg 11.len_reload_timing: the write falls in the cycle before the clock tick (the bus runs the APU first, so the
        // tick of the cycle that follows the write sees the pending load).
        var apu = Create();
        StartPulse1(apu, 0x00, 0x100, lengthIndex: 3); // length 2, not halted
        apu.WriteRegister(0x4017, 0x00);
        Cycles(apu, 4);
        while (apu.FrameCounterCycle < 14912)
        {
            apu.ClockCpuCycle();
        }

        int before = apu.Pulse1.LengthCounter;
        Assert.True(before > 0);
        apu.WriteRegister(0x4003, 0x08); // length index 1 (254), loaded at the end of the next tick
        apu.ClockCpuCycle();             // 14913: length is clocked, the pending reload is dropped
        Assert.Equal(before - 1, apu.Pulse1.LengthCounter);
    }

    [Fact]
    public void Reload_Just_After_Length_Clock_Works_Normally()
    {
        var apu = Create();
        StartPulse1(apu, 0x00, 0x100, lengthIndex: 3);
        apu.WriteRegister(0x4017, 0x00);
        Cycles(apu, 4);
        while (apu.FrameCounterCycle < 14913)
        {
            apu.ClockCpuCycle();
        }

        apu.WriteRegister(0x4003, 0x08);
        apu.ClockCpuCycle();

        Assert.Equal(254, apu.Pulse1.LengthCounter);
    }

    [Fact]
    public void Reset_Clears_4015_Frame_Irq_And_Keeps_Triangle_Length()
    {
        var apu = Create();
        apu.WriteRegister(0x4015, 0x0F);
        apu.WriteRegister(0x4003, 0x08);
        apu.WriteRegister(0x400B, 0x08);
        apu.WriteRegister(0x4017, 0x40);
        apu.ClockCpuCycle();

        apu.Reset();

        Assert.Equal(0, apu.Pulse1.LengthCounter);
        Assert.NotEqual(0, apu.Triangle.LengthCounter);
        Assert.False(apu.IrqLine);
        apu.WriteRegister(0x4015, 0x01);
        // Mode is unchanged by reset: IRQ inhibit stays on, so no frame IRQ comes.
        Cycles(apu, 40000);
        Assert.False(apu.IrqLine);
    }

    [Fact]
    public void Run_To_Pushes_One_Sample_Per_Cpu_Cycle_To_The_Sink()
    {
        var sink = new CountingSink();
        var apu = Create();
        apu.Sink = sink;

        apu.RunTo(100L * NesRegionTiming.Ntsc.CpuDivisor);

        // Cycles whose start lies in 0..1200 clocks: 101 of them.
        Assert.Equal(101, sink.Count);
        Assert.Equal(100L * NesRegionTiming.Ntsc.CpuDivisor, apu.Clock);
    }

    [Fact]
    public void Pal_Uses_The_Pal_Frame_Counter_Steps()
    {
        var apu = Create(NesRegionTiming.Pal);
        Cycles(apu, 100);
        apu.WriteRegister(0x4017, 0x00);
        int delay = apu.PendingFrameCounterDelay;
        int ticks = 0;
        while (!apu.IrqLine && ticks < 50000)
        {
            apu.ClockCpuCycle();
            ticks++;
        }

        Assert.Equal(delay + 33252, ticks);
    }

    [Fact]
    public void Mixer_Pulse_Only_Matches_Formula()
    {
        float expected = (float)(95.88 / ((8128.0 / 15) + 100));

        Assert.Equal(expected, NesMixer.Mix(15, 0, 0, 0, 0), 1e-6f);
        Assert.Equal(expected, NesMixer.Mix(0, 15, 0, 0, 0), 1e-6f);

        for (int sum = 1; sum <= 30; sum++)
        {
            Assert.Equal(95.88 / ((8128.0 / sum) + 100), NesMixer.Pulse(sum), 1e-6);
        }
    }

    [Fact]
    public void Mixer_Tnd_Matches_Formula()
    {
        foreach ((int t, int n, int d) in new[] { (15, 0, 0), (0, 15, 0), (0, 0, 127), (15, 15, 127), (7, 3, 64), (1, 1, 1) })
        {
            double expected = 159.79 / ((1.0 / ((t / 8227.0) + (n / 12241.0) + (d / 22638.0))) + 100.0);

            Assert.Equal(expected, NesMixer.Tnd(t, n, d), 1e-6);
        }

        // Full scale of both parts: about 1.0 (nesdev: the output range is 0.0 to 1.0).
        Assert.InRange(NesMixer.Mix(15, 15, 15, 15, 127), 0.99f, 1.02f);
    }

    [Fact]
    public void Mixer_Silence_Is_Zero()
    {
        Assert.Equal(0f, NesMixer.Mix(0, 0, 0, 0, 0));
        Assert.Equal(0f, Create().Output());
    }

    [Fact]
    public void Output_Uses_The_Mixer_And_Adds_Mapper_Expansion_Audio()
    {
        var apu = Create(mapper: new ExpansionMapper(0.25f));
        StartPulse1(apu, 0xFF, 8); // duty 3 (75%), halt, constant volume 15
        float max = 0;
        for (int i = 0; i < 1000; i++)
        {
            apu.ClockCpuCycle();
            max = Math.Max(max, apu.Output());
        }

        Assert.Equal(0.25f + NesMixer.Mix(15, 0, 0, 0, 0), max, 1e-6f);
        Assert.Equal(0.25f, Create(mapper: new ExpansionMapper(0.25f)).Output(), 1e-6f);
    }

    private sealed class CountingSink : INesAudioSink
    {
        public int Count { get; private set; }

        public void Push(float sample) => Count++;
    }

    private sealed class ExpansionMapper(float level) : INesMapper
    {
        public bool CpuRead(ushort address, out byte value)
        {
            value = 0;
            return false;
        }

        public void CpuWrite(ushort address, byte value)
        {
        }

        public byte PpuRead(ushort address) => 0;

        public void PpuWrite(ushort address, byte value)
        {
        }

        public float ExpansionAudio() => level;

        public byte[]? BatteryRam => null;

        public byte[] CaptureState() => [];

        public void RestoreState(byte[] state)
        {
        }
    }
}
