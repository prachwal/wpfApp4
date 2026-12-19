using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class LocalMooneyeMapperTheoryAttribute : TheoryAttribute
{
    public LocalMooneyeMapperTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_MOONEYE_DIR") is null)
            Skip = "Set WPFAPP_GAMEBOY_MOONEYE_DIR to the Mooneye ROM directory.";
    }
}

public sealed class MooneyeMapperTests
{
    [LocalMooneyeMapperTheory]
    [InlineData("mbc2/bits_ramg.gb")]
    [InlineData("mbc2/bits_romb.gb")]
    [InlineData("mbc1/multicart_rom_8Mb.gb")]
    [InlineData("mbc1/bits_bank1.gb")]
    [InlineData("mbc1/bits_bank2.gb")]
    [InlineData("mbc1/bits_mode.gb")]
    [InlineData("mbc1/bits_ramg.gb")]
    [InlineData("mbc1/ram_256kb.gb")]
    [InlineData("mbc1/ram_64kb.gb")]
    [InlineData("mbc1/rom_16Mb.gb")]
    [InlineData("mbc1/rom_1Mb.gb")]
    [InlineData("mbc1/rom_2Mb.gb")]
    [InlineData("mbc1/rom_4Mb.gb")]
    [InlineData("mbc1/rom_512kb.gb")]
    [InlineData("mbc1/rom_8Mb.gb")]
    [InlineData("mbc2/bits_unused.gb")]
    [InlineData("mbc2/ram.gb")]
    [InlineData("mbc2/rom_1Mb.gb")]
    [InlineData("mbc2/rom_2Mb.gb")]
    [InlineData("mbc2/rom_512kb.gb")]
    [InlineData("mbc5/rom_16Mb.gb")]
    [InlineData("mbc5/rom_1Mb.gb")]
    [InlineData("mbc5/rom_2Mb.gb")]
    [InlineData("mbc5/rom_32Mb.gb")]
    [InlineData("mbc5/rom_4Mb.gb")]
    [InlineData("mbc5/rom_512kb.gb")]
    [InlineData("mbc5/rom_64Mb.gb")]
    [InlineData("mbc5/rom_8Mb.gb")]
    public void MapperTestReportsSuccess(string relativePath)
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_MOONEYE_DIR")!;
        var machine = new GameBoyMachine(File.ReadAllBytes(Path.Combine(directory, "emulator-only", relativePath)));
        while (machine.TotalTCycles < 250_000_000)
        {
            uint pc = machine.Cpu.ProgramCounter;
            if (pc < 0x8000 && machine.Bus.Read((ushort)pc) == 0x40)
            {
                if (machine.Cpu.GetRegister("B") == 0x42)
                {
                    byte[] state = machine.Bus.Ppu.CaptureState();
                    string screen = string.Join(Environment.NewLine, Enumerable.Range(0, 18)
                        .Select(row => System.Text.Encoding.ASCII.GetString(state, 28 + 0x1800 + row * 32, 20)));
                    Assert.Fail(screen);
                }
                Assert.Equal(0x0305, machine.Cpu.GetRegister("BC"));
                Assert.Equal(0x080D, machine.Cpu.GetRegister("DE"));
                Assert.Equal(0x1522, machine.Cpu.GetRegister("HL"));
                return;
            }
            machine.StepInstruction();
        }
        Assert.Fail("Mooneye did not reach its result breakpoint.");
    }
}
