using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class MooneyeTimerTests
{
    [LocalMooneyeMapperTheory]
    [InlineData("div_write.gb")]
    [InlineData("rapid_toggle.gb")]
    [InlineData("tim00_div_trigger.gb")]
    [InlineData("tim00.gb")]
    [InlineData("tim01_div_trigger.gb")]
    [InlineData("tim01.gb")]
    [InlineData("tim10_div_trigger.gb")]
    [InlineData("tim10.gb")]
    [InlineData("tim11_div_trigger.gb")]
    [InlineData("tim11.gb")]
    [InlineData("tima_reload.gb")]
    [InlineData("tima_write_reloading.gb")]
    [InlineData("tma_write_reloading.gb")]
    public void TimerTestReportsSuccess(string rom)
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_MOONEYE_DIR")!;
        var machine = new GameBoyMachine(File.ReadAllBytes(Path.Combine(directory, "acceptance", "timer", rom)));
        while (machine.TotalTCycles < 250_000_000)
        {
            uint pc = machine.Cpu.ProgramCounter;
            if (pc < 0x8000 && machine.Bus.Read((ushort)pc) == 0x40)
            {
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
