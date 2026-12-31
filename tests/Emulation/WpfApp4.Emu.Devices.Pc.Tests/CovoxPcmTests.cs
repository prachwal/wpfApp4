using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class CovoxPcmTests(ITestOutputHelper output)
{
    [Fact]
    public void AdvanceProducesStablePcmSequence()
    {
        const long clockHz = 1_193_182;
        var covox = new Covox(clockHz);
        var scalarReference = new ScalarCovoxReference(clockHz);
        covox.Write(0xE0);
        scalarReference.Write(0xE0);
        covox.Advance(10_000);
        scalarReference.Advance(10_000);
        covox.Write(0x20);
        scalarReference.Write(0x20);
        covox.Advance(123_456);
        scalarReference.Advance(123_456);
        covox.Write(0x80);
        scalarReference.Write(0x80);
        covox.Advance(9_000);
        scalarReference.Advance(9_000);
        covox.Write(0xFF);
        scalarReference.Write(0xFF);
        covox.Advance(200_000);
        scalarReference.Advance(200_000);

        var samples = new short[covox.AvailableSamples];
        var count = covox.ReadSamples(samples);
        var expected = new short[scalarReference.AudioStats.Buffered];
        Assert.Equal(expected.Length, scalarReference.Read(expected));
        Assert.Equal(expected, samples);
        var hash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(samples.AsSpan(0, count))));
        Assert.Equal(12_657, count);
        Assert.Equal("D76203914885F6C9C9A88838FCC14BF32E53A10B9138371A90E73A67B1FADA8A", hash);
        Assert.Equal(0, covox.AudioStats.Dropped);
        output.WriteLine($"Covox reference PCM: count={count}, SHA-256={hash}");
    }
}
