using System.Security.Cryptography;
using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class LocalAcid2TheoryAttribute : TheoryAttribute
{
    public LocalAcid2TheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_ACID2_DIR") is null)
            Skip = "Set WPFAPP_GAMEBOY_ACID2_DIR to the gameboy ROM directory.";
    }
}

public sealed class Acid2Tests
{
    [LocalAcid2Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeCgbAcidHellMatchesKnownOutput(bool revisionC)
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_ACID2_DIR")!;
        var machine = new GameBoyMachine(File.ReadAllBytes(Path.Combine(directory, "cgb-acid-hell/cgb-acid-hell.gbc")),
            isCgb: true, cgbRevisionC: revisionC);
        while (machine.TotalTCycles < 15_000_000)
        {
            uint pc = machine.Cpu.ProgramCounter;
            if (pc < 0x8000 && machine.Bus.Read((ushort)pc) == 0x40)
            {
                // CGB-D retains two differing pixels from the author's reference.
                AssertFrameHash(machine, revisionC ? "6AA607D047E6E22E1ECE8E4FB697B81FEE32F6B590040FD8E32477EC0046FF60"
                    : "8CFDE11011E14F2EBD39597873B9FE1D9AD096946B67F33A7E345250BD85913A",
                    $"cgb-acid-hell-{(revisionC ? "c" : "d")}.rgb");
                return;
            }
            machine.StepInstruction();
        }
        Assert.Fail("cgb-acid-hell did not reach its result breakpoint.");
    }

    // Reference PNGs converted to packed RGB, without color correction.
    [LocalAcid2Theory]
    [InlineData("dmg-acid2/dmg-acid2.gb", false, "2BA8286C29AE381838C71A88614302CE05F2B26102D1ED8DC51E25F83FCCCC67")]
    [InlineData("dmg-acid2/dmg-acid2.gb", true, "809006777F2BD065D41541B6D3BA3AE2D7574D5662E69014681ED82E48F772BC")]
    [InlineData("cgb-acid2/cgb-acid2.gbc", true, "DF86492849E620D0CD2D421013795997D083DDC2A1EF216B44BF6B9B2F603803")]
    public void ReferenceFrameMatches(string rom, bool cgb, string expected)
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_ACID2_DIR")!;
        var machine = new GameBoyMachine(File.ReadAllBytes(Path.Combine(directory, rom)), isCgb: cgb);
        for (int frame = 0; frame < 120; frame++) machine.RunFrame();
        AssertFrameHash(machine, expected, Path.GetFileName(rom) + (cgb ? "-cgb" : "-dmg") + ".rgb");
    }

    private static void AssertFrameHash(GameBoyMachine machine, string expected, string? dumpName = null)
    {
        uint[] pixels = new uint[GameBoyMachine.Width * GameBoyMachine.Height];
        machine.CopyFrameTo(pixels);
        byte[] rgb = new byte[pixels.Length * 3];
        for (int i = 0; i < pixels.Length; i++)
        {
            rgb[i * 3] = (byte)(pixels[i] >> 16);
            rgb[i * 3 + 1] = (byte)(pixels[i] >> 8);
            rgb[i * 3 + 2] = (byte)pixels[i];
        }
        if (dumpName is not null && Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_ACID2_DUMP") is string dump)
            File.WriteAllBytes(Path.Combine(dump, dumpName), rgb);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(rgb)));
    }
}
