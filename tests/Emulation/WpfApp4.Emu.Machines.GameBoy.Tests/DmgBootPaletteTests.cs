using System.Text;
using WpfApp4.Emu.Devices.GameBoy;
using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class DmgBootPaletteTests
{
    [Theory]
    [InlineData("TETRIS", 1, false, 0x03FF)]
    [InlineData("TETRIS", 0x33, true, 0x03FF)]
    [InlineData("TETRIS", 0, false, 0x1BEF)]
    [InlineData("MOGURANYA", 1, false, 0x42B5)]
    public void CompatibilityBootSelectsPaletteFromLicenseAndTitle(string title, byte license, bool newLicense, ushort expected)
    {
        byte[] rom = new byte[0x8000];
        Encoding.ASCII.GetBytes(title).CopyTo(rom, 0x134);
        rom[0x14B] = license;
        if (newLicense) { rom[0x144] = (byte)'0'; rom[0x145] = (byte)'1'; }
        var machine = new GameBoyMachine(rom, isCgb: true);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var ppu = machine.Bus.Ppu;
            ppu.WriteRegister(0x68, 2);
            int low = ppu.ReadRegister(0x69);
            ppu.WriteRegister(0x68, 3);
            Assert.Equal((int)expected, low | (ppu.ReadRegister(0x69) << 8));
            machine.Reset();
        }
    }

    [Theory]
    [InlineData(GameBoyButtons.Right, 0x03EA)]
    [InlineData(GameBoyButtons.Left, 0x7E8C)]
    [InlineData(GameBoyButtons.Up, 0x32BF)]
    [InlineData(GameBoyButtons.Down, 0x4A5F)]
    [InlineData(GameBoyButtons.Right | GameBoyButtons.A, 0x1BEF)]
    [InlineData(GameBoyButtons.Left | GameBoyButtons.A, 0x6E31)]
    [InlineData(GameBoyButtons.Up | GameBoyButtons.A, 0x421F)]
    [InlineData(GameBoyButtons.Down | GameBoyButtons.A, 0x03FF)]
    [InlineData(GameBoyButtons.Right | GameBoyButtons.B, 0x4200)]
    [InlineData(GameBoyButtons.Left | GameBoyButtons.B, 0x5294)]
    [InlineData(GameBoyButtons.Up | GameBoyButtons.B, 0x4279)]
    [InlineData(GameBoyButtons.Down | GameBoyButtons.B, 0x03FF)]
    public void CompatibilityBootOverridesPaletteFromStartupButtons(GameBoyButtons buttons, ushort expectedColor1)
    {
        byte[] rom = new byte[0x8000];
        Encoding.ASCII.GetBytes("TETRIS").CopyTo(rom, 0x134);
        rom[0x14B] = 1;

        var machine = new GameBoyMachine(rom, isCgb: true, bootButtons: buttons);
        var ppu = machine.Bus.Ppu;
        ppu.WriteRegister(0x68, 2);
        int low = ppu.ReadRegister(0x69);
        ppu.WriteRegister(0x68, 3);
        Assert.Equal((int)expectedColor1, low | (ppu.ReadRegister(0x69) << 8));

        // Also verify runtime Reset while holding buttons overrides title palette.
        var runtimeMachine = new GameBoyMachine(rom, isCgb: true);
        runtimeMachine.SetButtons(buttons);
        runtimeMachine.Reset();
        var runtimePpu = runtimeMachine.Bus.Ppu;
        runtimePpu.WriteRegister(0x68, 2);
        int runtimeLow = runtimePpu.ReadRegister(0x69);
        runtimePpu.WriteRegister(0x68, 3);
        Assert.Equal((int)expectedColor1, runtimeLow | (runtimePpu.ReadRegister(0x69) << 8));
    }
}
