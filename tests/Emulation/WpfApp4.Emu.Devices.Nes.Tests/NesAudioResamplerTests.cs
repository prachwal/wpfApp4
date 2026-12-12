using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class NesAudioResamplerTests
{
    private static readonly int Ntsc = NesRegionTiming.Ntsc.CpuClockHz;
    private static readonly int Pal = NesRegionTiming.Pal.CpuClockHz;

    [Fact]
    public void Constant_Input_Converges_To_Zero_After_HighPass()
    {
        var resampler = new NesAudioResampler(Ntsc);
        var buffer = new short[1024];
        for (int second = 0; second < 2; second++)
        {
            for (int i = 0; i < Ntsc; i++)
            {
                resampler.Push(0.7f);
                if ((i & 0x3FFF) == 0x3FFF)
                {
                    Drain(resampler, buffer, out var peak);
                    if (second == 1)
                    {
                        Assert.True(peak <= 2, $"peak {peak} after the high-pass settled");
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Output_Rate_Matches_44100_Per_Second_Of_Cpu_Time_Ntsc_And_Pal(bool pal)
    {
        int cpuHz = pal ? Pal : Ntsc;
        const int seconds = 5;
        var resampler = new NesAudioResampler(cpuHz);
        var buffer = new short[4096];
        long total = 0;
        for (long i = 0; i < (long)cpuHz * seconds; i++)
        {
            resampler.Push(0.3f);
            if ((i & 0x3FFF) == 0x3FFF)
            {
                total += resampler.ReadSamples(buffer);
            }
        }

        total += resampler.ReadSamples(buffer);
        Assert.Equal(44_100, resampler.SampleRate);
        Assert.Equal(44_100L * seconds, total);
    }

    [Fact]
    public void Underrun_Returns_Silence()
    {
        var resampler = new NesAudioResampler(Ntsc);
        var buffer = new short[100];
        Array.Fill(buffer, (short)7);

        Assert.Equal(0, resampler.ReadSamples(buffer));
        Assert.All(buffer, s => Assert.Equal(0, s));

        // Partial: 1000 CPU cycles are about 24 output samples, the rest of the buffer is zero.
        for (int i = 0; i < 1000; i++)
        {
            resampler.Push(1f);
        }

        Array.Fill(buffer, (short)7);
        int real = resampler.ReadSamples(buffer);
        Assert.InRange(real, 23, 25);
        for (int i = real; i < buffer.Length; i++)
        {
            Assert.Equal(0, buffer[i]);
        }
    }

    [Fact]
    public void Square_Wave_Fundamental_Preserved()
    {
        const double freq = 440.0;
        const float level = 0.5f;
        var resampler = new NesAudioResampler(Ntsc);
        var output = new List<short>();
        var buffer = new short[4096];
        for (long i = 0; i < Ntsc; i++)
        {
            resampler.Push(((i * 880L / Ntsc) & 1) == 0 ? level : 0f);
            if ((i & 0x3FFF) == 0x3FFF)
            {
                int n = resampler.ReadSamples(buffer);
                output.AddRange(buffer.AsSpan(0, n).ToArray());
            }
        }

        int rest = resampler.ReadSamples(buffer);
        output.AddRange(buffer.AsSpan(0, rest).ToArray());

        // Last 0.5 s = exactly 220 periods; amplitude of the fundamental by correlation.
        int count = 22_050;
        int start = output.Count - count;
        double re = 0, im = 0;
        for (int n = 0; n < count; n++)
        {
            double phase = 2 * Math.PI * freq * (start + n) / 44_100.0;
            re += output[start + n] * Math.Cos(phase);
            im += output[start + n] * Math.Sin(phase);
        }

        double amplitude = 2.0 * Math.Sqrt((re * re) + (im * im)) / count;
        double expected = (4 / Math.PI) * (level / 2) * NesAudioResampler.OutputScale;
        Assert.InRange(amplitude / expected, 0.95, 1.05);
    }

    [Fact]
    public void Triangle_Alternating_Every_Cpu_Cycle_Does_Not_Alias()
    {
        // Triangle with period 0/1 (hardware: ~1.79 MHz): the input flips every CPU cycle.
        const float a = 0.25f;
        var resampler = new NesAudioResampler(Ntsc);
        var buffer = new short[4096];
        double sumSquares = 0;
        long samples = 0;
        for (int i = 0; i < Ntsc; i++)
        {
            resampler.Push(0.5f + (((i & 1) == 0) ? a : -a));
            if ((i & 0x3FFF) == 0x3FFF)
            {
                int n = resampler.ReadSamples(buffer);
                if (i > Ntsc / 2)
                {
                    for (int k = 0; k < n; k++)
                    {
                        sumSquares += (double)buffer[k] * buffer[k];
                    }

                    samples += n;
                }
            }
        }

        double rms = Math.Sqrt(sumSquares / samples);
        double inputAmplitude = a * NesAudioResampler.OutputScale;
        Assert.True(rms < 0.02 * inputAmplitude, $"rms {rms} vs input amplitude {inputAmplitude}");
    }

    [Fact]
    public void Chain_Is_Minus3dB_At_14kHz_And_Flat_Below()
    {
        double reference = SineGain(1_000);
        double at14k = 20 * Math.Log10(SineGain(14_000) / reference);
        double at8k = 20 * Math.Log10(SineGain(8_000) / reference);

        Assert.InRange(at14k, -3.5, -2.5);
        Assert.InRange(at8k, -1.0, 0.0);
    }

    [Fact]
    public void Ten_Hz_Is_Attenuated_By_The_HighPass()
    {
        double at10 = 20 * Math.Log10(SineGain(10) / SineGain(1_000));

        // First-order 37 Hz high-pass: 10 Hz is about -11.6 dB (nesdev: the NES blocks DC and the lowest bass).
        Assert.InRange(at10, -12.6, -10.6);
    }

    // Amplitude of a steady sine (cycle-rate input, mixer-like offset) after the chain, from the last 0.5 s of output.
    private static double SineGain(double hz)
    {
        const float amplitude = 0.25f;
        var resampler = new NesAudioResampler(Ntsc);
        var output = new List<short>();
        var buffer = new short[4096];
        for (long i = 0; i < Ntsc * 2L; i++)
        {
            resampler.Push(0.5f + (amplitude * (float)Math.Sin(2 * Math.PI * hz * i / Ntsc)));
            if ((i & 0x3FFF) == 0x3FFF)
            {
                int n = resampler.ReadSamples(buffer);
                output.AddRange(buffer.AsSpan(0, n).ToArray());
            }
        }

        int count = 22_050; // 0.5 s: a whole number of periods for every frequency used here
        int start = output.Count - count;
        double re = 0, im = 0;
        for (int n = 0; n < count; n++)
        {
            double phase = 2 * Math.PI * hz * (start + n) / 44_100.0;
            re += output[start + n] * Math.Cos(phase);
            im += output[start + n] * Math.Sin(phase);
        }

        return 2.0 * Math.Sqrt((re * re) + (im * im)) / count / (amplitude * NesAudioResampler.OutputScale);
    }

    [Fact]
    public void Overflow_Drops_Oldest_Samples()
    {
        var kept = new NesAudioResampler(Ntsc);
        var reference = new NesAudioResampler(Ntsc);
        var rng = new Random(1234);
        var refOut = new List<short>();
        var buffer = new short[4096];
        int cycles = Ntsc * 2; // about 88 200 output samples, ring holds RingCapacity
        for (int i = 0; i < cycles; i++)
        {
            float sample = (float)rng.NextDouble();
            kept.Push(sample);
            reference.Push(sample);
            if ((i & 0x3FF) == 0x3FF)
            {
                int n = reference.ReadSamples(buffer);
                refOut.AddRange(buffer.AsSpan(0, n).ToArray());
            }
        }

        refOut.AddRange(buffer.AsSpan(0, reference.ReadSamples(buffer)).ToArray());

        var all = new short[NesAudioResampler.RingCapacity + 100];
        int got = kept.ReadSamples(all);

        Assert.Equal(NesAudioResampler.RingCapacity, got);
        Assert.True(refOut.Count > got);
        for (int i = 0; i < got; i++)
        {
            Assert.Equal(refOut[refOut.Count - got + i], all[i]);
        }
    }

    [Fact]
    public void Push_And_Read_From_Two_Threads_Do_Not_Throw()
    {
        var resampler = new NesAudioResampler(Ntsc);
        int cycles = Ntsc * 2;
        long consumed = 0;
        Exception? failure = null;
        using var done = new ManualResetEventSlim();
        var reader = new Thread(() =>
        {
            try
            {
                var buffer = new short[512];
                while (!done.IsSet)
                {
                    consumed += resampler.ReadSamples(buffer);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        reader.Start();
        for (int i = 0; i < cycles; i++)
        {
            resampler.Push(((i >> 11) & 1) == 0 ? 0.6f : 0.1f);
        }

        done.Set();
        reader.Join();
        var rest = new short[NesAudioResampler.RingCapacity];
        consumed += resampler.ReadSamples(rest);

        Assert.Null(failure);
        Assert.InRange(consumed, 1, 88_201);
    }

    [Fact]
    public void Push_Allocates_Nothing()
    {
        var resampler = new NesAudioResampler(Ntsc);
        var buffer = new short[4096];
        for (int i = 0; i < 200_000; i++)
        {
            resampler.Push(i * 1e-6f);
            if ((i & 0xFFFF) == 0xFFFF)
            {
                resampler.ReadSamples(buffer);
            }
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000_000; i++)
        {
            resampler.Push((i & 255) * 0.003f);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
    }

    private static int Drain(NesAudioResampler resampler, short[] buffer, out int peak)
    {
        int n = resampler.ReadSamples(buffer);
        peak = 0;
        for (int i = 0; i < n; i++)
        {
            peak = Math.Max(peak, Math.Abs((int)buffer[i]));
        }

        return n;
    }
}
