using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class MooneyeTimingTests
{

    [LocalMooneyeMapperTheory]
    [InlineData("call_cc_timing.gb", false)]
    [InlineData("call_cc_timing2.gb", false)]
    [InlineData("call_timing.gb", false)]
    [InlineData("call_timing2.gb", false)]
    [InlineData("jp_cc_timing.gb", false)]
    [InlineData("jp_timing.gb", false)]
    [InlineData("pop_timing.gb", false)]
    [InlineData("push_timing.gb", false)]
    [InlineData("ret_cc_timing.gb", false)]
    [InlineData("ret_timing.gb", false)]
    [InlineData("reti_intr_timing.gb", false)]
    [InlineData("reti_timing.gb", false)]
    [InlineData("rst_timing.gb", false)]
    [InlineData("oam_dma_start.gb", false)]
    [InlineData("oam_dma_start.gb", true)]
    [InlineData("oam_dma_restart.gb", false)]
    [InlineData("oam_dma_restart.gb", true)]
    [InlineData("oam_dma_timing.gb", false)]
    [InlineData("oam_dma_timing.gb", true)]
    public void TimingReportsSuccess(string name, bool cgb)
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_GAMEBOY_MOONEYE_DIR")!;
        var machine = new GameBoyMachine(File.ReadAllBytes(Path.Combine(directory, "acceptance", name)), isCgb: cgb);
        while (machine.TotalTCycles < 25_000_000)
        {
            uint pc = machine.Cpu.ProgramCounter;
            if (pc < 0x8000 && machine.Bus.Read((ushort)pc) == 0x40)
            {
                if (machine.Cpu.GetRegister("B") == 0x42)
                {
                    byte[] state = machine.Bus.Ppu.CaptureState();
                    string screen = string.Join(Environment.NewLine, Enumerable.Range(0, 18)
                        .Select(row => System.Text.Encoding.ASCII.GetString(state, 28 + 0x1800 + row * 32, 20)).Where(s => s.Contains(':')));
                    Assert.Fail($"VRAM0={state[28]:X2}, OAM0={state[28 + 0x2000]:X2}, mode={machine.Bus.Ppu.Mode}\n{screen}");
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

    [Fact]
    public void RestartKeepsOldTransferUntilNewPageStartsAndSurvivesRestore()
    {
        var bus = new GameBoyBus();
        bus.Write(0xFF40, 0);
        bus.Write(0xC000, 0x11);
        bus.Write(0xC001, 0x12);
        bus.Write(0xC002, 0x13);
        bus.Write(0xD000, 0x21);
        bus.Write(0xFF46, 0xC0);
        Assert.Equal(0, bus.Read(0xFE00));
        bus.AdvanceTCycles(4);
        Assert.Equal(0xFF, bus.Read(0xFE00));
        bus.AdvanceTCycles(4);
        bus.Write(0xFF46, 0xD0);
        var restored = new GameBoyBus();
        restored.RestoreState(bus.CaptureState());
        bus.AdvanceTCycles(4);
        restored.AdvanceTCycles(4);
        byte[] oam = bus.Ppu.CaptureState();
        Assert.Equal(0x12, oam[28 + 0x2000 + 1]);
        bus.AdvanceTCycles(4);
        restored.AdvanceTCycles(4);
        bus.AdvanceTCycles(159 * 4);
        restored.AdvanceTCycles(159 * 4);
        Assert.Equal(0x21, bus.Read(0xFE00));
        Assert.Equal(0, bus.Read(0xFE01));
        Assert.Equal(bus.CaptureState().Ppu, restored.CaptureState().Ppu);
    }
}
