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
        string osPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "mtx", "os.rom"));
        string pagedPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "mtx", "paged.rom"));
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
    public void ShiftedQuotePressesMachineShiftAndTwo()
    {
        var machine = MtxMachine.Create();
        Assert.True(machine.SetPcKey(PcKey.D2, PcKeyModifiers.Shift, true));
        machine.Bus.Out(0x05, 0xfd);
        Assert.Equal(0xfd, machine.Bus.In(0x05));
        machine.Bus.Out(0x05, 0xbf);
        Assert.Equal(0xfe, machine.Bus.In(0x05));
        machine.SetPcKey(PcKey.D2, PcKeyModifiers.None, false);
        Assert.Equal(0xff, machine.Bus.In(0x05));
    }

    [Fact]
    public void NamedMtxImageLoadsWithRom()
    {
        string? imagePath = Environment.GetEnvironmentVariable("MTX_TEST_IMAGE");
        if (string.IsNullOrEmpty(imagePath)) return;
        string directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "mtx"));
        byte[] image = File.ReadAllBytes(imagePath);
        int systemBase = image[16] | image[17] << 8;
        int programOffset = 18 + 0xfb4b - systemBase;
        var machine = MtxMachine.Create(File.ReadAllBytes(Path.Combine(directory, "os.rom")), File.ReadAllBytes(Path.Combine(directory, "paged.rom")));
        for (int i = 0; i < 150; i++) machine.StepFrame();
        machine.Bus.SetTape(new MtxTape(image, false));
        void Key(string key)
        {
            machine.SetKey(key, true);
            for (int i = 0; i < 5; i++) machine.StepFrame();
            machine.SetKey(key, false);
            for (int i = 0; i < 5; i++) machine.StepFrame();
        }
        void Quote()
        {
            machine.SetKey("LeftShift", true);
            Key("D2");
            machine.SetKey("LeftShift", false);
        }
        foreach (string key in new[] { "L", "O", "A", "D", "Space" }) Key(key);
        Quote();
        foreach (string key in new[] { "D", "E", "M", "O" }) Key(key);
        Quote();
        Key("Enter");
        for (int i = 0; i < 7000; i++) machine.StepFrame();
        byte[] memory = new byte[0xc000];
        for (int i = 0; i < memory.Length; i++) memory[i] = machine.Bus.Read((ushort)(i + 0x4000));
        Assert.True(memory.AsSpan().IndexOf(image.AsSpan(programOffset, 32)) >= 0,
            $"PC={machine.Cpu.ProgramCounter:X4}, tape={machine.Bus.CaptureState().Tape}");
    }

    [Fact]
    public void RomInoutReadsTapeThroughCtc()
    {
        string directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "mtx"));
        if (!File.Exists(Path.Combine(directory, "os.rom")) || !File.Exists(Path.Combine(directory, "paged.rom"))) return;
        var machine = MtxMachine.Create(File.ReadAllBytes(Path.Combine(directory, "os.rom")), File.ReadAllBytes(Path.Combine(directory, "paged.rom")));
        for (int i = 0; i < 150; i++) machine.StepFrame();
        machine.Bus.SetTape(new MtxTape([0x54, 0x45, 0x53, 0x54], false));
        machine.Bus.Write(0xfd68, 1);
        machine.Bus.Write(0xeff0, 0x00);
        machine.Bus.Write(0xeff1, 0x80);
        machine.Bus.Write(0x8000, 0x76);
        machine.Cpu.SetRegister("SP", 0xeff0);
        machine.Cpu.SetRegister("HL", 0x9000);
        machine.Cpu.SetRegister("DE", 4);
        machine.Cpu.SetRegister("PC", 0x0aae);
        for (int i = 0; i < 150; i++) machine.StepFrame();
        Assert.Equal("TEST"u8.ToArray(), Enumerable.Range(0x9000, 4).Select(a => machine.Bus.Read((ushort)a)).ToArray());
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

        // Drive row 2 active-low; Ctrl is col 0 and Tab is col 8 (port 0x06 bit 0).
        machine.Bus.Out(0x05, 0xFB);
        Assert.True(machine.SetPcKey(PcKey.LeftCtrl, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.RightCtrl, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.Tab, PcKeyModifiers.None, true));
        Assert.Equal(0xFE, machine.Bus.In(0x05));
        Assert.Equal(0xFE, machine.Bus.In(0x06));

        machine.ReleaseAllKeys();
        Assert.Equal(0xFF, machine.Bus.In(0x05));
        Assert.Equal(0xFF, machine.Bus.In(0x06));
        machine.Bus.Out(0x05, 0xDF);
        Assert.Equal(0xFF, machine.Bus.In(0x05));
    }
}
