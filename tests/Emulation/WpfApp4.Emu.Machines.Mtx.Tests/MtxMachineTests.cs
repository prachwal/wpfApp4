using Xunit;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.Mtx;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public class MtxMachineTests
{
    [Fact]
    public void CreateMtx512InitializesSuccessfully()
    {
        var machine = MtxMachine.Create(profile: MtxMachine.ProfileMtx512);
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);
        Assert.True(machine.Bus.Is512);
    }

    [Fact]
    public void CreateMtx500InitializesSuccessfully()
    {
        var machine = MtxMachine.Create(profile: MtxMachine.ProfileMtx500);
        Assert.NotNull(machine);
        Assert.False(machine.Bus.Is512);
    }

    [Fact]
    public void BusPageRegisterWriteStoresValue()
    {
        var bus = new MtxBus(is512: true);
        bus.Out(0x00, 0x8F);
        Assert.Equal(0x8F, bus.PageRegister);
    }

    [Fact]
    public void SetKeyTypesPrintIntoBasicWithRom()
    {
        string osPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "roms", "mtx", "os.rom"));
        string pagedPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "roms", "mtx", "paged.rom"));
        if (!File.Exists(osPath) || !File.Exists(pagedPath))
        {
            return;
        }

        var machine = MtxMachine.Create(File.ReadAllBytes(osPath), File.ReadAllBytes(pagedPath));
        for (int i = 0; i < 120; i++) machine.StepFrame();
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
        Assert.Contains("PRINT 12", sb.ToString());
    }

    [Fact]
    public void MatrixKeyboardSetPcKeyAndReleaseAllKeysUpdateMatrix()
    {
        var machine = MtxMachine.Create();
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine);
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine.Bus);

        // Drive row 5 active-low (0xDF = ~(1 << 5)); A is row 5, col 0 (bit 0 active-low)
        machine.Bus.Out(0x05, 0xDF);
        Assert.Equal(0xFF, machine.Bus.In(0x05));

        Assert.True(machine.SetPcKey(PcKey.A, PcKeyModifiers.None, true));
        Assert.Equal(0xFE, machine.Bus.In(0x05));

        // Drive row 2 active-low (0xFB = ~(1 << 2)); Ctrl is row 2, col 0 and Up is row 2, col 8 (port 0x06 bit 0)
        machine.Bus.Out(0x05, 0xFB);
        Assert.True(machine.SetPcKey(PcKey.LeftCtrl, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.RightCtrl, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.Up, PcKeyModifiers.None, true));
        Assert.Equal(0xFE, machine.Bus.In(0x05));
        Assert.Equal(0xFE, machine.Bus.In(0x06));

        machine.ReleaseAllKeys();
        Assert.Equal(0xFF, machine.Bus.In(0x05));
        Assert.Equal(0xFF, machine.Bus.In(0x06));
        machine.Bus.Out(0x05, 0xDF);
        Assert.Equal(0xFF, machine.Bus.In(0x05));
    }
}
