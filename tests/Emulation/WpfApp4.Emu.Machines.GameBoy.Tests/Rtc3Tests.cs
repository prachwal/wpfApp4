using System.Security.Cryptography;
using WpfApp4.Emu.Devices.GameBoy;
using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class LocalRtc3TheoryAttribute : TheoryAttribute
{
    public LocalRtc3TheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_RTC3_DIR") is null)
            Skip = "Set WPFAPP_GAMEBOY_RTC3_DIR to the rtc3test directory.";
    }
}

public sealed class Rtc3Tests
{
    [LocalRtc3Theory]
    [InlineData(0, "080D96AF906E81FE8C7B7FCEAC0DA71740464E86F681B33BC45AA62E00BB5CDD")]
    [InlineData(1, "00DDFD326681007FAD55AC84BEA0C8F2B4AB44ADBBD5C13D1DE2613A59C493D6")]
    [InlineData(2, "5012BB04020D592CE67FF8AE72C178D8E229C86207BD2D8E3606BD5A79C898ED")]
    public void RtcResultMatchesReference(int selection, string expected)
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_RTC3_DIR")!;
        var machine = new GameBoyMachine(File.ReadAllBytes(Path.Combine(directory, "rtc3test.gb")));
        for (int i = 0; i < 120; i++) machine.RunFrame();
        for (int i = 0; i < selection; i++) Press(GameBoyButtons.Down);
        Press(GameBoyButtons.A);
        uint[] pixels = new uint[160 * 144];
        byte[] rgb = new byte[pixels.Length * 3];
        for (int second = 0; second < 60; second++)
        {
            for (int frame = 0; frame < 60; frame++) machine.RunFrame();
            machine.CopyFrameTo(pixels);
            for (int i = 0; i < pixels.Length; i++)
            {
                rgb[i * 3] = (byte)(pixels[i] >> 16);
                rgb[i * 3 + 1] = (byte)(pixels[i] >> 8);
                rgb[i * 3 + 2] = (byte)pixels[i];
            }
            if (Convert.ToHexString(SHA256.HashData(rgb)) == expected) return;
        }
        Assert.Fail("RTC test did not reach its reference screen.");

        void Press(GameBoyButtons button)
        {
            machine.SetButtons(button);
            for (int frame = 0; frame < 3; frame++) machine.RunFrame();
            machine.SetButtons(GameBoyButtons.None);
            for (int frame = 0; frame < 3; frame++) machine.RunFrame();
        }
    }
}
