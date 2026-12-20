using Xunit;
using WpfApp4.Emu.Machines.Svi;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public class SviMachineTests
{
    [Fact]
    public void CreateSvi328_AndRunFrame()
    {
        var machine = SviMachine.Create();
        Assert.NotNull(machine);
        machine.StepFrame();
        Assert.True(machine.FrameVersion > 0);
    }

    [Fact]
    public void TestIoPorts_AndCartridge()
    {
        var bus = new SviBus();
        bus.Out(0x81, 0x00); // VDP control
        bus.Out(0x88, 0x07); // PSG register select
        bus.Out(0x8C, 0x3F); // PSG data write
        
        byte ppi = bus.In(0x98);
        Assert.Equal(0xFF, ppi);

        byte[] cart = [0x3E, 0x42]; // LD A, $42
        bus.InsertCartridge(cart);
        Assert.Equal(0x3E, bus.Read(0x4000));
        Assert.Equal(0x42, bus.Read(0x4001));
    }

    [Fact]
    public void CaptureAndRestore_State()
    {
        var machine = SviMachine.Create();
        var snapshot = machine.Capture();
        Assert.NotNull(snapshot);
        machine.Restore(snapshot);
    }

    [Fact]
    public void SetKeyTypesPrintIntoBasicWithRom()
    {
        string romPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "roms", "svi", "bios.rom"));
        if (!File.Exists(romPath))
        {
            return;
        }

        var machine = SviMachine.Create(File.ReadAllBytes(romPath));
        for (int i = 0; i < 300; i++) machine.StepFrame();
        foreach (var k in new[] { "P", "R", "I", "N", "T", "SPACE", "D1", "D2" })
        {
            machine.SetKey(k, true);
            for (int i = 0; i < 5; i++) machine.StepFrame();
            machine.SetKey(k, false);
            for (int i = 0; i < 5; i++) machine.StepFrame();
        }
        int nameBase = (machine.Bus.Vdp.Registers[2] & 0x0F) * 0x400;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 960; i++)
        {
            byte b = machine.Bus.Vdp.Vram[nameBase + i];
            sb.Append(b >= 32 && b < 127 ? (char)b : '.');
        }
        Assert.Contains("PRINT", sb.ToString());
    }

    [Fact]
    public void MatrixKeyboardSetPcKeyAndReleaseAllKeysUpdateMatrix()
    {
        var machine = SviMachine.Create();
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine);
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine.Bus);

        // Select row 2 (A is row 2, col 1 -> bit 1 active-low)
        machine.Bus.Out(0x9A, 0x02);
        Assert.Equal(0xFF, machine.Bus.In(0x99));

        Assert.True(machine.SetPcKey(PcKey.A, PcKeyModifiers.None, true));
        Assert.Equal(0xFD, machine.Bus.In(0x99));

        // Shared shift cell (row 6, col 0 -> bit 0 active-low)
        machine.Bus.Out(0x9A, 0x06);
        Assert.True(machine.SetPcKey(PcKey.LeftShift, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.RightShift, PcKeyModifiers.None, true));
        Assert.Equal(0xFE, machine.Bus.In(0x99));
        Assert.True(machine.SetPcKey(PcKey.LeftShift, PcKeyModifiers.None, false));
        Assert.Equal(0xFE, machine.Bus.In(0x99));

        machine.ReleaseAllKeys();
        Assert.Equal(0xFF, machine.Bus.In(0x99));
        machine.Bus.Out(0x9A, 0x02);
        Assert.Equal(0xFF, machine.Bus.In(0x99));
    }
}
