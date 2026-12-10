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
}
