using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class LocalMagenHdmaFactAttribute : FactAttribute
{
    public LocalMagenHdmaFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_MAGEN_HDMA_ROM") is null)
            Skip = "Set WPFAPP_MAGEN_HDMA_ROM to the MagenTests hblank_vram_dma.gbc file.";
    }
}

public sealed class MagenHdmaTests
{
    [LocalMagenHdmaFact]
    public void HaltPreventsTheSecondHardwareTestTransfer()
    {
        var machine = new GameBoyMachine(File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_MAGEN_HDMA_ROM")!), isCgb: true);
        while (!(machine.Cpu.Halted && machine.Bus.HdmaActive) && machine.TotalTCycles < 10_000_000)
            machine.StepInstruction();
        Assert.True(machine.Cpu.Halted && machine.Bus.HdmaActive);
        while (machine.Bus.Ppu.Mode != 0 && machine.TotalTCycles < 10_000_000) machine.StepInstruction();
        Assert.Equal(0, machine.Bus.Ppu.Mode);
        byte[] before = ReadTileMap(machine);
        Assert.Contains(before, value => value != 0);

        long end = machine.TotalTCycles + 2 * 70224;
        while ((machine.TotalTCycles < end || machine.Bus.Ppu.Mode != 0) && machine.TotalTCycles < end + 70224)
            machine.StepInstruction();
        Assert.Equal(0, machine.Bus.Ppu.Mode);
        Assert.True(machine.Cpu.Halted && machine.Bus.HdmaActive);
        Assert.Equal(before, ReadTileMap(machine));
    }

    private static byte[] ReadTileMap(GameBoyMachine machine)
    {
        byte[] map = new byte[0x400];
        for (int i = 0; i < map.Length; i++) map[i] = machine.Bus.Ppu.ReadVram((ushort)(0x9800 + i));
        return map;
    }
}
