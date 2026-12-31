using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class SoundBlasterPcmTests(ITestOutputHelper output)
{
    private sealed class SilentDma : ISoundBlasterDma
    {
        public bool ReadByte(out byte value, out bool terminalCount)
        {
            value = 0;
            terminalCount = false;
            return false;
        }
    }

    [Fact]
    public void DspOutputProducesStablePcmSequence()
    {
        const long clockHz = 1_193_182;
        var soundBlaster = new SoundBlaster(clockHz, new SilentDma(), () => { });
        SendCommand(soundBlaster, 0x10, 0xF0);
        soundBlaster.Advance(10_000);
        SendCommand(soundBlaster, 0x10, 0x30);
        soundBlaster.Advance(20_000);

        var samples = new short[soundBlaster.AudioStats.Buffered];
        var count = soundBlaster.MixInto(samples);
        var hash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(samples.AsSpan(0, count))));
        Assert.Equal(1_108, count);
        Assert.Equal("A4ADC46BB4F9C8179898BC9F9662F468B6D80D603BC96375AC610A631D5410F5", hash);
        Assert.Equal(0, soundBlaster.AudioStats.Dropped);
        output.WriteLine($"Sound Blaster reference PCM: count={count}, SHA-256={hash}");
    }

    private static void SendCommand(SoundBlaster soundBlaster, params byte[] bytes)
    {
        foreach (var value in bytes)
        {
            soundBlaster.Out(0x22C, value);
            soundBlaster.Advance(10);
        }
    }
}
