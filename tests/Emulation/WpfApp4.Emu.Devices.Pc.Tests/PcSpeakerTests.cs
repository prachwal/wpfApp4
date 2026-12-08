using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class PcSpeakerTests
{
    private static (Pit8253 Pit, Ppi8255 Ppi, PcSpeaker Speaker) Create()
    {
        var pit = new Pit8253();
        var ppi = new Ppi8255(ibm5150: true);
        return (pit, ppi, new PcSpeaker(pit, ppi));
    }

    private static void ProgramChannel2(Pit8253 pit, byte mode, ushort divisor)
    {
        pit.Out(0x43, (byte)(0x80 | 0x30 | (mode << 1))); // channel 2, lobyte/hibyte
        pit.Out(0x42, (byte)divisor);
        pit.Out(0x42, (byte)(divisor >> 8));
    }

    [Fact]
    public void Speaker_ShouldPlayToneFromChannel2_WhenGateAndDataBitsAreSet()
    {
        var (pit, ppi, speaker) = Create();
        ProgramChannel2(pit, 3, 1356); // the BIOS beep: 1193182 / 1356 = 880 Hz
        Assert.False(speaker.State.Enabled); // PPI bits still off

        ppi.Out(0x61, 0x03);
        Assert.True(speaker.State.Enabled);
        Assert.InRange(speaker.State.FrequencyHz, 879, 881);

        ppi.Out(0x61, 0x01); // gate only: no sound
        Assert.False(speaker.State.Enabled);
    }

    [Fact]
    public void Speaker_ShouldStaySilent_ForNonPeriodicModesAndInaudibleFrequencies()
    {
        var (pit, ppi, speaker) = Create();
        ppi.Out(0x61, 0x03);
        ProgramChannel2(pit, 0, 1000);   // one-shot, not a tone
        Assert.False(speaker.State.Enabled);
        ProgramChannel2(pit, 3, 20);     // ~59.7 kHz: ultrasonic
        Assert.False(speaker.State.Enabled);
        ProgramChannel2(pit, 3, 0);      // divisor 65536 = 18.2 Hz: below the audible range
        Assert.False(speaker.State.Enabled);
        ProgramChannel2(pit, 2, 2386);   // mode 2 (rate generator) at 500 Hz still plays
        Assert.InRange(speaker.State.FrequencyHz, 499, 501);
    }
}
