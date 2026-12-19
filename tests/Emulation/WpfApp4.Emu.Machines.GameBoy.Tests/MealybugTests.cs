using System.IO.Compression;
using System.Security.Cryptography;
using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class LocalMealybugFactAttribute : FactAttribute
{
    public LocalMealybugFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_ZIP") is null
            && Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DIR") is null)
            Skip = "Set WPFAPP_MEALYBUG_ZIP or WPFAPP_MEALYBUG_DIR to the Mealybug ROMs.";
    }
}

public sealed class MealybugTests
{
    // CGB C/D reference colors normalized to the emulator's grayscale compatibility palette.
    private const string CgbWindowToggleHash = "EAAAF9F2CD4A23134053F4C29FDB05943393B25C2C3482AC99C4D721799C6AC9";

    [LocalMealybugFact]
    public void WindowEnableToggleMatchesDmgReference() =>
        AssertFrame("m2_win_en_toggle.gb", "EDBCC1C92D5811AF136D3D4BF8720A49121EDFC8930C0EA2F376022CA7BC693A");

    [LocalMealybugFact]
    public void WxFiveMatchesDmgReference() =>
        AssertFrame("m3_wx_5_change.gb", "9C113DF85030573CACA9443997CD25174825FCB25A2FA790329B7C4A253EBED9");

    [LocalMealybugFact]
    public void BackgroundMapChangeMatchesDmgReference() =>
        AssertFrame("m3_lcdc_bg_map_change.gb", "1CF9EAE8D09D5607341D93AA1486A7FD5B2856981180C7AD6C6E8AE41CA5C760");

    [LocalMealybugFact]
    public void WindowEnableToggleMatchesCgbCReference() =>
        AssertFrame("m2_win_en_toggle.gb", CgbWindowToggleHash, cgbRevisionC: true);

    [LocalMealybugFact]
    public void WindowEnableToggleMatchesCgbDReference() =>
        AssertFrame("m2_win_en_toggle.gb", CgbWindowToggleHash, cgbRevisionC: false);

    private static void AssertFrame(string name, string expectedHash, bool? cgbRevisionC = null)
    {
        byte[] rom;
        if (Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_DIR") is string directory)
            rom = File.ReadAllBytes(Path.Combine(directory, name));
        else
        {
            using ZipArchive archive = ZipFile.OpenRead(Environment.GetEnvironmentVariable("WPFAPP_MEALYBUG_ZIP")!);
            ZipArchiveEntry entry = Assert.Single(archive.Entries, item => item.Name == name);
            using Stream stream = entry.Open();
            using MemoryStream buffer = new();
            stream.CopyTo(buffer);
            rom = buffer.ToArray();
        }
        GameBoyMachine machine = new(rom, isCgb: cgbRevisionC.HasValue, cgbRevisionC: cgbRevisionC == true);
        while (machine.TotalTCycles < 15_000_000)
        {
            uint pc = machine.Cpu.ProgramCounter;
            if (pc < 0x8000 && machine.Bus.Read((ushort)pc) == 0x40)
            {
                uint[] pixels = new uint[160 * 144];
                machine.CopyFrameTo(pixels);
                byte[] rgb = new byte[pixels.Length * 3];
                for (int i = 0; i < pixels.Length; i++)
                {
                    uint color = cgbRevisionC.HasValue ? pixels[i] switch
                    {
                        0xFF7BFF31 or 0xFFFF8484 => 0xFFADADAD,
                        0xFF0063C6 or 0xFF943939 => 0xFF525252,
                        _ => pixels[i]
                    } : pixels[i];
                    rgb[i * 3] = (byte)(color >> 16);
                    rgb[i * 3 + 1] = (byte)(color >> 8);
                    rgb[i * 3 + 2] = (byte)color;
                }
                Assert.Equal(expectedHash, Convert.ToHexString(SHA256.HashData(rgb)));
                return;
            }
            machine.StepInstruction();
        }
        Assert.Fail("ROM did not reach LD B,B within the cycle limit.");
    }
}
