using System.Text;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000AudioProbeFactAttribute : FactAttribute
{
    public X68000AudioProbeFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WPFAPP_X68000_AUDIO_PROBE")))
            Skip = "Set WPFAPP_X68000_AUDIO_PROBE to the output WAV path.";
    }
}

public sealed class X68000AudioProbeTests
{
    [Fact]
    public void MdfourierChannelPairsProduceStereoAndRelease()
    {
        // Register settings from ArtemioUrbina/mdf-x68000, ymloadchannel and ymPlay.
        for (int pair = 0; pair < 4; pair++)
        {
            X68000Opm opm = new();
            void Write(int register, int value)
            {
                opm.WriteAddress((byte)register);
                opm.WriteData((byte)value);
            }
            foreach (int channel in new[] { pair, pair + 4 })
            {
                Write(0x38 + channel, 0);
                for (int slot = 0; slot < 4; slot++)
                {
                    int offset = slot * 8 + channel;
                    Write(0x40 + offset, 4); Write(0x60 + offset, 0);
                    Write(0x80 + offset, slot == 0 ? 0x5F : 0x1F);
                    Write(0xA0 + offset, 0x1F); Write(0xC0 + offset, 0);
                    Write(0xE0 + offset, 0x0F);
                }
                Write(0x20 + channel, channel == pair ? 0x47 : 0x87);
                Write(0x28 + channel, 0x6C);
                Write(0x08, 0x78 + channel);
            }
            short[] samples = new short[882];
            opm.Advance(100_000);
            Assert.Equal(441, opm.ReadStereoSamples(samples));
            long left = 0, right = 0;
            for (int i = 0; i < samples.Length; i += 2)
            {
                left += Math.Abs((int)samples[i]); right += Math.Abs((int)samples[i + 1]);
            }
            Assert.True(left > 0 && right > 0);
            Write(0x08, pair); Write(0x08, pair + 4);
            opm.Advance(100_000);
            Assert.Equal(441, opm.ReadStereoSamples(samples));
            long release = 0;
            foreach (short sample in samples) release += Math.Abs((int)sample);
            Assert.True(release < left + right);
        }
    }

    [X68000AudioProbeFact]
    public void WriteStereoToneProbe()
    {
        var opm = new X68000Opm();
        static void Write(X68000Opm device, byte register, byte value)
        {
            device.WriteAddress(register);
            device.WriteData(value);
        }
        // Channel 0, algorithm 7, only operator 1 keyed, KC 4A, multiplier 1.
        Write(opm, 0x20, 0x47); Write(opm, 0x28, 0x4A); Write(opm, 0x30, 0);
        Write(opm, 0x40, 1); Write(opm, 0x60, 0x20); Write(opm, 0x80, 31);
        Write(opm, 0xA0, 0); Write(opm, 0xC0, 0); Write(opm, 0xE0, 15);
        Write(opm, 0x08, 8);
        const int framesPerSegment = X68000Opm.SampleRate / 10;
        short[] samples = new short[framesPerSegment * 2 * 3];
        for (int segment = 0; segment < 3; segment++)
        {
            if (segment == 1) Write(opm, 0x20, 0x87);
            if (segment == 2) Write(opm, 0x08, 0);
            opm.Advance(1_000_000); // 100 ms at 10 MHz.
            Assert.Equal(framesPerSegment, opm.ReadStereoSamples(samples.AsSpan(segment * framesPerSegment * 2, framesPerSegment * 2)));
        }
        string path = Environment.GetEnvironmentVariable("WPFAPP_X68000_AUDIO_PROBE")!;
        using var output = new BinaryWriter(File.Create(path), Encoding.ASCII);
        output.Write("RIFF"u8); output.Write(36 + samples.Length * 2); output.Write("WAVEfmt "u8);
        output.Write(16); output.Write((short)1); output.Write((short)2); output.Write(X68000Opm.SampleRate);
        output.Write(X68000Opm.SampleRate * 4); output.Write((short)4); output.Write((short)16);
        output.Write("data"u8); output.Write(samples.Length * 2);
        foreach (short sample in samples) output.Write(sample);
    }
}
