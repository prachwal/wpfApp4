using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public class BbcMicroMachineTests
{
    [Fact]
    public void CreateBbcBInitializesSuccessfully()
    {
        var machine = BbcMicroMachine.Create(profile: BbcMicroMachine.ProfileBbcB);
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);
        Assert.True(machine.Bus.IsModelB);
        Assert.Equal(32 * 1024, machine.Bus.RamSize);
        Assert.Equal((640, 256), machine.FrameSize);
    }

    [Fact]
    public void CreateBbcAInitializes16KbMirroredRam()
    {
        var machine = BbcMicroMachine.Create(profile: BbcMicroMachine.ProfileBbcA);
        Assert.NotNull(machine);
        Assert.False(machine.Bus.IsModelB);
        Assert.Equal(16 * 1024, machine.Bus.RamSize);

        machine.Bus.Write(0x1234, 0x5A);
        Assert.Equal(0x5A, machine.Bus.Read(0x5234));
    }

    [Fact]
    public void BusRomSelectPagesSidewaysRomSlots()
    {
        var bus = new BbcMicroBus(isModelB: true);
        byte[] slot3 = new byte[16 * 1024];
        byte[] slot15 = new byte[16 * 1024];
        slot3[0x0010] = 0x33;
        slot15[0x0010] = 0xF5;

        bus.LoadSidewaysRom(3, slot3);
        bus.LoadSidewaysRom(15, slot15);

        bus.Write(0xFE30, 0x03);
        Assert.Equal(0x03, bus.RomSelect);
        Assert.Equal(0x33, bus.Read(0x8010));

        bus.Write(0xFE30, 0x0F);
        Assert.Equal(0x0F, bus.RomSelect);
        Assert.Equal(0xF5, bus.Read(0x8010));

        bus.Write(0xFE30, 0x02);
        Assert.Equal(0xFF, bus.Read(0x8010));
    }

    [Fact]
    public void BusSheilaDevicesAreMappedCorrectly()
    {
        var bus = new BbcMicroBus(isModelB: true);

        // CRTC at 0xFE00 / 0xFE01
        bus.Write(0xFE00, 14);
        bus.Write(0xFE01, 0x12);
        bus.Write(0xFE00, 15);
        bus.Write(0xFE01, 0x34);
        Assert.Equal((ushort)0x1234, bus.Crtc.CursorAddress);

        // Video ULA at 0xFE20 / 0xFE21
        bus.Write(0xFE20, 0x9C);
        Assert.Equal(0x9C, bus.VideoUla.Control);
        bus.Write(0xFE21, 0x86); // Logical 8 -> Physical ~(6) & 0x0F = 9 (Red + Flash)
        Assert.Equal(0x09, bus.VideoUla.GetPhysicalColour(8));

        // System VIA at 0xFE40..0xFE4F and User VIA at 0xFE60..0xFE6F
        bus.Write(0xFE43, 0xAA); // Sys VIA DDRA
        Assert.Equal(0xAA, bus.Read(0xFE43));
        bus.Write(0xFE63, 0x55); // User VIA DDRA
        Assert.Equal(0x55, bus.Read(0xFE63));

        // WD1793 FDC at 0xFE84..0xFE87 (Track register)
        bus.Write(0xFE85, 17);
        Assert.Equal(17, bus.Read(0xFE85));
    }

    [Fact]
    public void VideoUlaRendersMode0AndMode2AndMode7()
    {
        var ula = new BbcVideoUla();
        var crtc = new Crtc6545();
        byte[] ram = new byte[32 * 1024];
        uint[] frame = new uint[BbcVideoUla.FrameSize];

        // Mode 7 Teletext 40x25
        crtc.Write(0, 12); crtc.Write(1, 0x28);
        crtc.Write(0, 13); crtc.Write(1, 0x00);
        ula.WriteControl(0x4B);
        ram[BbcVideoUla.Mode7BaseAddress] = (byte)'A';
        ula.RenderFrame(ram, crtc, 0x3000, frame, flashPhase: false);
        Assert.Contains(frame, px => px != 0xFF000000);

        // Mode 0 (1 bpp, 80 cols x 256 lines -> 0x3000)
        crtc.Write(0, 1); crtc.Write(1, 80);
        crtc.Write(0, 6); crtc.Write(1, 32);
        crtc.Write(0, 9); crtc.Write(1, 7);
        crtc.Write(0, 12); crtc.Write(1, 0x06); // 0x0600 << 3 = 0x3000
        crtc.Write(0, 13); crtc.Write(1, 0x00);
        ula.WriteControl(0x9C);
        ula.WritePalette(0x07); // Logical 0 -> Black
        ula.WritePalette(0x80); // Logical 8 -> White
        ram[0x3000] = 0x80; // Top-left pixel on
        ula.RenderFrame(ram, crtc, 0x3000, frame, flashPhase: false);
        Assert.Equal(0xFFFFFFFFu, frame[0]);
        Assert.Equal(0xFF000000u, frame[1]);

        // Mode 2 (4 bpp, 160x256 scaled 4x -> 640x256)
        ula.WriteControl(0xF4); // 2 MHz + code 1 => 4 bpp
        ula.WritePalette(0xF6); // Logical 15 -> Red (physical 1 = ~6 & 7)
        ram[0x3000] = 0xAA; // Pixel 0 logical = 15, Pixel 1 logical = 0
        ula.RenderFrame(ram, crtc, 0x3000, frame, flashPhase: false);
        Assert.Equal(0xFFFF0000u, frame[0]);
        Assert.Equal(0xFFFF0000u, frame[3]);
        Assert.Equal(0xFF000000u, frame[4]);
    }

    [Fact]
    public void JoystickUpdatesSystemViaFireAndAdcAxes()
    {
        var machine = BbcMicroMachine.Create();
        machine.SetJoystick(1, JoystickButtons.Left | JoystickButtons.Fire);

        // Fire button 1 is active low on System VIA Port B bit 4
        byte portB = machine.Bus.Read(0xFE40);
        Assert.Equal(0, portB & 0x10);

        // ADC channel 0 (Joy 1 X) -> Left = 0xFFFF
        machine.Bus.Write(0xFEC0, 0);
        Assert.Equal(0xFF, machine.Bus.Read(0xFEC1));

        machine.SetJoystick(1, JoystickButtons.Right);
        portB = machine.Bus.Read(0xFE40);
        Assert.NotEqual(0, portB & 0x10);
        machine.Bus.Write(0xFEC0, 0);
        Assert.Equal(0x00, machine.Bus.Read(0xFEC1));
    }

    [Fact]
    public void CaptureAndRestoreRoundTripsState()
    {
        var machine = BbcMicroMachine.Create();
        machine.Bus.Write(0x0100, 0xAB);
        machine.Bus.Write(0xFE30, 0x07);
        machine.Bus.Write(0xFE20, 0x88);
        machine.StepFrame();

        var snapshot = machine.Capture();

        machine.Bus.Write(0x0100, 0x00);
        machine.Bus.Write(0xFE30, 0x00);
        machine.Bus.Write(0xFE20, 0x4B);

        machine.Restore(snapshot);

        Assert.Equal(0xAB, machine.Bus.Read(0x0100));
        Assert.Equal(0x07, machine.Bus.RomSelect);
        Assert.Equal(0x88, machine.Bus.VideoUla.Control);
    }

    [Fact]
    public void StepFrameAdvancesAndExposesMode7BannerText()
    {
        var machine = BbcMicroMachine.Create();
        long initialVersion = machine.FrameVersion;
        machine.StepFrame();

        Assert.True(machine.FrameVersion > initialVersion);
        string text = machine.ReadScreenText();
        Assert.Contains("Acorn Computer 32K", text);

        uint[] argb = new uint[BbcVideoUla.FrameSize];
        long copiedVersion = machine.CopyFrameTo(argb);
        Assert.Equal(machine.FrameVersion, copiedVersion);
        Assert.Contains(argb, px => px != 0xFF000000);
    }

    [Fact]
    public void SetKeyTypesIntoBasicWithOsRom()
    {
        string osPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "bbcmicro", "os.rom"));
        string basicPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "bbcmicro", "basic.rom"));
        if (!File.Exists(osPath) || !File.Exists(basicPath))
        {
            return;
        }

        var machine = BbcMicroMachine.Create(File.ReadAllBytes(osPath), File.ReadAllBytes(basicPath));
        for (int i = 0; i < 120; i++) machine.StepFrame();

        machine.SetKey("A", true);
        for (int i = 0; i < 5; i++) machine.StepFrame();
        machine.SetKey("A", false);
        for (int i = 0; i < 5; i++) machine.StepFrame();

        machine.SetKey("B", true);
        for (int i = 0; i < 5; i++) machine.StepFrame();
        machine.SetKey("B", false);
        for (int i = 0; i < 5; i++) machine.StepFrame();

        Assert.Contains("AB", machine.ReadScreenText());
    }
}
