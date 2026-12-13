using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaAudioTests
{
    [Fact]
    public void VolumeZeroIsSilentAndNonZeroEmitsScaledSamples()
    {
        Via6522 via = new();
        LisaAudio audio = new(via);

        // Volume 0 (default): samples are 0
        audio.Advance(5_000);
        short[] buf = new short[128];
        int count = audio.ReadSamples(buf);
        Assert.True(count > 0);
        Assert.All(buf[..count], s => Assert.Equal(0, s));

        // Set Port B output bits 0-2 to volume 5 and toggle CB2 high via PCR manual mode
        via.Write(2, 0x07); // DDRB
        via.Write(0, 0x05); // ORB volume = 5
        via.Write(12, 0xE0); // PCR CB2 manual output high
        Assert.Equal(5, audio.Volume);
        Assert.True(audio.Cb2Level);

        audio.Advance(5_000);
        count = audio.ReadSamples(buf);
        Assert.True(count > 0);
        Assert.All(buf[..count], s => Assert.True(s > 0));

        // Snapshot & restore keeps volume and CB2 state
        LisaAudioSnapshot state = audio.Capture();
        audio.Reset();
        Assert.Equal(0, audio.Volume);
        audio.Restore(state);
        Assert.Equal(5, audio.Volume);
        Assert.True(audio.Cb2Level);
    }
}
