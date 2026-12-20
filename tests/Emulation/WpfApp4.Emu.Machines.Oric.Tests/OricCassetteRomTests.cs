using WpfApp4.Emu.Machines.Oric;
using Xunit;

namespace WpfApp4.Emu.Machines.Oric.Tests;

public sealed class OricCassetteRomTests
{
    [Fact]
    public void AtmosRomLoadsMachineCodeFromCb1AndExecutesIt()
    {
        string romPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "oric", "basic11b.rom"));
        if (!File.Exists(romPath)) return;

        byte[] program = [0xA9, 0x42, 0x8D, 0x00, 0x06, 0x60];
        List<byte> tap = [.. Enumerable.Repeat((byte)0x16, 160), 0x24, 0, 0, 0x80, 0, 0x05, 0x05, 0x05, 0x00, 0];
        tap.AddRange("PROBE"u8.ToArray());
        tap.Add(0);
        tap.AddRange(program);

        OricMachine machine = OricMachine.Create(rom: File.ReadAllBytes(romPath));
        for (int i = 0; i < 200; i++) machine.StepFrame();
        Assert.True(machine.LoadTape(tap.ToArray()));
        Assert.NotEqual(0xA9, machine.Bus.Read(0x0500));
        Assert.True(machine.TypeText("cload \"probe\"\r"));
        for (int i = 0; i < 250; i++) machine.StepFrame();

        Assert.True(machine.Capture().Bus.TapeEdgeIndex > 512);
        for (int i = 0; i < program.Length; i++) Assert.Equal(program[i], machine.Bus.Read((ushort)(0x0500 + i)));
        Assert.DoesNotContain("Errors found", machine.ReadScreenText(), StringComparison.Ordinal);
        Assert.True(machine.TypeText("call 1280\r"));
        for (int i = 0; i < 100; i++) machine.StepFrame();
        Assert.Equal(0x42, machine.Bus.Read(0x0600));
    }
}
