using System.Text;
using Xunit;
using WpfApp4.Emu.Music.Sid;

namespace WpfApp4.Modules.Music.Tests;

/// <summary>The SID player's mini-C64 drives play from the shared CIA (timer A) or from the raster frame.</summary>
public sealed class SidPlayerTimingTests
{
    private static byte[] Psid(bool ciaSpeed)
    {
        byte[] psid = new byte[0x7C + 2];
        Encoding.ASCII.GetBytes("PSID").CopyTo(psid, 0);
        psid[0x05] = 2; psid[0x07] = 0x7C;                       // version 2, data at $7C
        psid[0x08] = 0x10; psid[0x0A] = 0x10; psid[0x0C] = 0x10; psid[0x0D] = 0x01; // load/init $1000, play $1001
        psid[0x0F] = 1; psid[0x11] = 1;                          // one song, start song 1
        if (ciaSpeed) psid[0x15] = 1;                            // speed bit for song 1: CIA timer
        psid[0x7C] = 0x60; psid[0x7D] = 0x60;                    // RTS, RTS
        return psid;
    }

    [Theory]
    [InlineData(false, 50)] // PAL raster frame
    [InlineData(true, 60)]  // KERNAL CIA1 timer A, about 60 Hz
    public void PlayIsCalledAtTheRateOfItsSource(bool ciaSpeed, int expectedPerSecond)
    {
        using var player = new SidPlayer(PsidHeader.Parse(Psid(ciaSpeed)), "PSID");
        short[] samples = new short[player.SampleRate];
        player.Render(samples, null, samples.Length);
        Assert.InRange(player.PlayCalls, expectedPerSecond - 2, expectedPerSecond + 2);
    }
}
