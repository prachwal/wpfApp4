namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoRs232RomTests
{
    [Fact]
    public void DeluxePakRomOpensItsConfigurationMenu()
    {
        string directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "coco"));
        string basic = Path.Combine(directory, "bas13.rom");
        string extended = Path.Combine(directory, "extbas11.rom");
        string pak = Path.Combine(directory, "rs232.rom");
        if (!File.Exists(basic) || !File.Exists(extended) || !File.Exists(pak)) return;

        byte[] system = new byte[CoCoBus.SystemRomSize];
        File.ReadAllBytes(extended).CopyTo(system, 0);
        File.ReadAllBytes(basic).CopyTo(system, 0x2000);
        var machine = CoCoMachine.Create(systemRom: system);
        machine.Bus.AttachRs232Pak(File.ReadAllBytes(pak));
        for (int i = 0; i < 120; i++) machine.StepFrame();
        Assert.True(machine.Bus.EnqueueText("EXEC 49152\r"));
        string screen = "";
        for (int i = 0; i < 300; i++)
        {
            machine.StepFrame();
            screen = string.Concat(Enumerable.Range(0, 512).Select(index =>
            {
                int value = machine.Bus.Read((ushort)(0x400 + index)) & 0x3f;
                return (char)(value < 32 ? value + 64 : value);
            }));
            if (screen.Contains("BAUD RATE", StringComparison.Ordinal)) break;
        }
        Assert.True(screen.Contains("BAUD RATE", StringComparison.Ordinal), $"PC={machine.Cpu.ProgramCounter:X4}, screen={screen}");
    }
}
