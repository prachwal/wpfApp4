using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.CosmacVip;
using Xunit;

namespace WpfApp4.Emu.Machines.CosmacVip.Tests;

public class CosmacVipMachineTests
{
    [Fact]
    public void Machine_InitializesAndResetsCorrectly()
    {
        var machine = CosmacVipMachine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Pixie);
        Assert.NotNull(machine.Keypad);
        Assert.False(machine.Pixie.DisplayEnabled);
    }

    [Fact]
    public void Pixie_InAndOutControlDisplay()
    {
        var pixie = new Cdp1861Pixie();
        Assert.False(pixie.DisplayEnabled);

        // IN 1
        pixie.Read(1);
        Assert.True(pixie.DisplayEnabled);
        Assert.True(pixie.Ef1Active);

        // OUT 1
        pixie.Write(1, 0);
        Assert.False(pixie.DisplayEnabled);
    }

    [Fact]
    public void Keypad_HandlesKeyInputAndEf3()
    {
        var keypad = new CosmacVipKeypadAndSound();
        Assert.True(keypad.Ef3State);

        keypad.SetKeyPressed(0x05);
        Assert.False(keypad.Ef3State);
        Assert.Equal(0x05, keypad.Read(2));

        keypad.ReleaseKey();
        Assert.True(keypad.Ef3State);
    }

    [Fact]
    public void Machine_LoadsAndExecutesProgram()
    {
        var machine = CosmacVipMachine.Create();
        byte[] program = [0xF8, 0x42, 0xA1, 0x30, 0x00]; // LDI #42, PLO R1, BR $0003 (infinite loop)
        machine.LoadProgram(0x0200, program, 0x0200);

        // Step a few instructions
        for (int i = 0; i < 3; i++)
        {
            _ = machine.Machine.RunInstruction();
        }

        Assert.Equal(0x42, ((IDebuggableCpu)machine.Machine.Cpu).GetRegister("R1"));
    }
}
