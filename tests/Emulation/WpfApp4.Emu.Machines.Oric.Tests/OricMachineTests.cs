using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Oric;
using Xunit;

namespace WpfApp4.Emu.Machines.Oric.Tests;

public class OricMachineTests
{
    [Fact]
    public void CreateAtmosInitializes48KbAnd240x224Frame()
    {
        var machine = OricMachine.Create(profile: OricMachine.ProfileAtmos);
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);
        Assert.True(machine.Bus.Is48k);
        Assert.Equal(48 * 1024, machine.Bus.RamSize);
        Assert.Equal((240, 224), machine.FrameSize);
        Assert.Equal(44_100, machine.SampleRate);
    }

    [Fact]
    public void CreateOric1Initializes16KbMirroredRam()
    {
        var machine = OricMachine.Create(profile: OricMachine.ProfileOric1);
        Assert.NotNull(machine);
        Assert.False(machine.Bus.Is48k);
        Assert.Equal(16 * 1024, machine.Bus.RamSize);

        machine.Bus.Write(0x1234, 0x5A);
        Assert.Equal(0x5A, machine.Bus.Read(0x5234));
        Assert.Equal(0x5A, machine.Bus.Read(0x9234));
    }

    [Fact]
    public void BusViaAndMicrodiscOverlayPagingWorkCorrectly()
    {
        byte[] rom = new byte[OricBus.SystemRomSize];
        rom[0x0010] = 0x42;
        byte[] eprom = new byte[OricBus.MicrodiscEpromSize];
        eprom[0x0010] = 0x77;

        var bus = new OricBus(rom, eprom, is48k: true);

        // VIA 6522 at 0x0300..0x030F
        bus.Write(0x0303, 0xAA); // DDRA
        Assert.Equal(0xAA, bus.Read(0x0303));

        // WD1793 FDC at 0x0310..0x0313 (Track register = 0x0311)
        bus.Write(0x0311, 23);
        Assert.Equal(23, bus.Read(0x0311));

        // Write to overlay RAM under 0xC000..0xFFFF while ROM is still enabled
        bus.Write(0xC010, 0x99);
        bus.Write(0xE010, 0x88);
        Assert.Equal(0x42, bus.Read(0xC010));

        // Microdisc 0x0314 bit 1 = 0 disables internal ROM, bit 7 = 1 disables EPROM -> 16 KB overlay RAM
        bus.Write(0x0314, 0x80);
        Assert.True(bus.RomDisabled);
        Assert.True(bus.EpromDisabled);
        Assert.Equal(0x99, bus.Read(0xC010));
        Assert.Equal(0x88, bus.Read(0xE010));

        // Microdisc 0x0314 bit 1 = 0, bit 7 = 0 -> Microdisc EPROM visible at 0xE000..0xFFFF
        bus.Write(0x0314, 0x00);
        Assert.False(bus.EpromDisabled);
        Assert.Equal(0x99, bus.Read(0xC010));
        Assert.Equal(0x77, bus.Read(0xE010));

        // Microdisc 0x0314 bit 1 = 1 -> Internal ROM re-enabled
        bus.Write(0x0314, 0x02);
        Assert.False(bus.RomDisabled);
        Assert.Equal(0x42, bus.Read(0xC010));
    }

    [Fact]
    public void ViaPortAndControlLinesDriveAy38910()
    {
        var bus = new OricBus(is48k: true);

        // Configure VIA DDRA = 0xFF (output)
        bus.Write(0x0303, 0xFF);
        // Latch AY register 8 (Channel A volume): ORA = 8, PCR = 0xEE (CA2=1, CB2=1 -> BDIR=1, BC1=1)
        bus.Write(0x030F, 0x08);
        bus.Write(0x030C, 0xEE);
        bus.Write(0x030C, 0xCC); // Inactive

        // Write value 0x0F to AY register 8: ORA = 0x0F, PCR = 0xEC (CA2=0, CB2=1 -> BDIR=1, BC1=0)
        bus.Write(0x030F, 0x0F);
        bus.Write(0x030C, 0xEC);
        bus.Write(0x030C, 0xCC);

        Assert.Equal(0x0F, bus.Psg.ReadRegister(8));

        // Read back via VIA Port A: DDRA = 0x00 (input), PCR = 0xCE (CA2=1, CB2=0 -> BDIR=0, BC1=1)
        bus.Write(0x0303, 0x00);
        bus.Write(0x030C, 0xCE);
        Assert.Equal(0x0F, bus.Read(0x030F));
    }

    [Fact]
    public void UlaRendersTextModeAndHiresWithSerialAttributes()
    {
        var ula = new OricUla();
        byte[] ram = new byte[64 * 1024];
        uint[] frame = new uint[OricUla.FrameSize];
        OricUla.PopulateBuiltInCharset(ram);

        // Text mode: Row 0 col 0 = paper Red (0x11), col 1 = ink Yellow (0x03), col 2 = 'A'
        Array.Fill(ram, (byte)' ', OricUla.TextBaseAddress, OricUla.TextColumns * OricUla.TextRows);
        ram[OricUla.TextBaseAddress + 0] = 0x11; // Paper Red
        ram[OricUla.TextBaseAddress + 1] = 0x03; // Ink Yellow
        ram[OricUla.TextBaseAddress + 2] = (byte)'A';
        ram[OricUla.TextBaseAddress + 3] = 0x80 | (byte)'A'; // Inverse 'A' (ink=4 Blue, paper=6 Cyan)
        ula.RenderFrame(ram, frame, flashPhase: true);

        // Col 0 is attribute -> all Red (0xFFFF0000)
        Assert.Equal(0xFFFF0000u, frame[0]);
        Assert.Equal(0xFFFF0000u, frame[5]);
        // Col 2 has 'A' (top pixel at col 2 * 6 + 3 = 15 is Yellow 0xFFFFFF00)
        Assert.Equal(0xFFFFFF00u, frame[2 * 6 + 3]);
        // Col 3 has inverse 'A' -> background is Cyan (1^7=6), foreground is Blue (3^7=4)
        Assert.Equal(0xFF00FFFFu, frame[3 * 6 + 0]);
        Assert.Equal(0xFF0000FFu, frame[3 * 6 + 3]);

        // Col 4 has 'E' -> row 1 has vertical bar on the left (px + 1), not mirrored to the right (px + 5)
        ram[OricUla.TextBaseAddress + 4] = (byte)'E';
        ula.RenderFrame(ram, frame, flashPhase: true);
        Assert.Equal(0xFFFFFF00u, frame[OricUla.FrameWidth + (4 * 6) + 1]);
        Assert.Equal(0xFFFF0000u, frame[OricUla.FrameWidth + (4 * 6) + 5]);

        // Hires mode: 0x1E in 0xBFDF switches scanlines 0..199 to hires (0xA000..0xBF3F)
        ram[0xBFDF] = 0x1E;
        ram[OricUla.HiresBaseAddress + 0] = 0x02; // Green ink
        ram[OricUla.HiresBaseAddress + 1] = 0x40 | 0x3F; // 6 pixels on
        ula.RenderFrame(ram, frame, flashPhase: true);
        Assert.True(ula.IsHires);
        Assert.Equal(0xFF000000u, frame[0]);
        Assert.Equal(0xFF00FF00u, frame[6]);
        Assert.Equal(0xFF00FF00u, frame[11]);
    }

    [Fact]
    public void UlaRenderFrameBestOfFiveAllocatesZeroBytes()
    {
        var ula = new OricUla();
        byte[] ram = new byte[64 * 1024];
        uint[] frame = new uint[OricUla.FrameSize];
        OricUla.PopulateBuiltInCharset(ram);

        // Warmup
        ula.RenderFrame(ram, frame, flashPhase: false);

        long bestAllocated = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            ula.RenderFrame(ram, frame, flashPhase: (i & 1) != 0);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < bestAllocated)
            {
                bestAllocated = allocated;
            }
        }

        Assert.Equal(0, bestAllocated);
    }

    [Fact]
    public void KeyboardMatrixAndJoystickInputWorkTogether()
    {
        var machine = OricMachine.Create();
        machine.SetKey("A", true);

        // Enable AY Port A as output (reg 7 bit 6 = 1) and drive all columns low (reg 14 = 0x00)
        machine.Bus.Write(0x0303, 0xFF);
        machine.Bus.Write(0x030F, 0x07);
        machine.Bus.Write(0x030C, 0xEE);
        machine.Bus.Write(0x030C, 0xCC);
        machine.Bus.Write(0x030F, 0x40);
        machine.Bus.Write(0x030C, 0xEC);
        machine.Bus.Write(0x030C, 0xCC);

        machine.Bus.Write(0x030F, 0x0E);
        machine.Bus.Write(0x030C, 0xEE);
        machine.Bus.Write(0x030C, 0xCC);
        machine.Bus.Write(0x030F, 0x00);
        machine.Bus.Write(0x030C, 0xEC);
        machine.Bus.Write(0x030C, 0xCC);

        // 'A' is Row 6, Col 5 -> VIA Port B row = 6 -> PB3 (0x08) must be set
        machine.Bus.Write(0x0302, 0x07); // PB0..PB2 output
        machine.Bus.Write(0x0300, 6);
        Assert.NotEqual(0, machine.Bus.Read(0x0300) & 0x08);

        machine.Bus.Write(0x0300, 1);
        Assert.Equal(0, machine.Bus.Read(0x0300) & 0x08);

        // Joystick 1 Fire maps to Space (Row 4, Col 0) + IJK when PB4 strobe is low
        machine.SetJoystick(1, JoystickButtons.Fire);
        machine.Bus.Write(0x0300, 4);
        Assert.NotEqual(0, machine.Bus.Read(0x0300) & 0x08);
    }

    [Fact]
    public void TapLoaderParsesAndLoadsProgram()
    {
        byte[] tap =
        [
            0x16, 0x16, 0x16, 0x24,
            0x00, 0x00, 0x00, 0x01,
            0x05, 0x03, // end = 0x0503
            0x05, 0x01, // start = 0x0501
            0x00,
            (byte)'T', (byte)'E', (byte)'S', (byte)'T', 0x00,
            0xAA, 0xBB, 0xCC
        ];

        var blocks = OricTapLoader.Parse(tap);
        var block = Assert.Single(blocks);
        Assert.Equal("TEST", block.FileName);
        Assert.True(block.AutoRun);
        Assert.Equal((ushort)0x0501, block.StartAddress);
        Assert.Equal((ushort)0x0503, block.EndAddress);
        Assert.Equal([0xAA, 0xBB, 0xCC], block.Payload);

        var machine = OricMachine.Create();
        Assert.True(machine.LoadTape(tap));
        Assert.Equal(0xAA, machine.Bus.Read(0x0501));
        Assert.Equal(0xBB, machine.Bus.Read(0x0502));
        Assert.Equal(0xCC, machine.Bus.Read(0x0503));
    }

    [Fact]
    public void CaptureAndRestoreRoundTripsState()
    {
        var machine = OricMachine.Create();
        machine.Bus.Write(0x0500, 0xAB);
        machine.Bus.Write(0x0314, 0x80); // Overlay RAM active
        machine.Bus.Write(0xC100, 0x55);
        machine.StepFrame();

        var snapshot = machine.Capture();

        machine.Bus.Write(0x0500, 0x00);
        machine.Bus.Write(0x0314, 0x02);
        machine.Bus.Write(0xC100, 0x00);

        machine.Restore(snapshot);

        Assert.Equal(0xAB, machine.Bus.Read(0x0500));
        Assert.True(machine.Bus.RomDisabled);
        Assert.Equal(0x55, machine.Bus.Read(0xC100));
    }

    [Fact]
    public void StepFrameAdvancesAndExecutesRomCode()
    {
        byte[] rom = new byte[OricBus.SystemRomSize];
        // Reset at $F000 (offset 0x3000): LDA #$4F ('O'); STA $BB80; JMP $F005
        rom[0x3000] = 0xA9; rom[0x3001] = 0x4F;
        rom[0x3002] = 0x8D; rom[0x3003] = 0x80; rom[0x3004] = 0xBB;
        rom[0x3005] = 0x4C; rom[0x3006] = 0x05; rom[0x3007] = 0xF0;
        rom[0x3FFC] = 0x00; rom[0x3FFD] = 0xF0;

        var machine = OricMachine.Create(rom: rom);
        long initialVersion = machine.FrameVersion;
        machine.StepFrame();

        Assert.True(machine.FrameVersion > initialVersion);
        Assert.Equal((byte)'O', machine.Bus.Read(OricUla.TextBaseAddress));

        uint[] argb = new uint[OricUla.FrameSize];
        long copiedVersion = machine.CopyFrameTo(argb);
        Assert.Equal(machine.FrameVersion, copiedVersion);
    }

    [Fact]
    public void SetKeyTypesIntoOricBasicWithoutGhostEight()
    {
        string romPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "roms", "oric", "basic11b.rom"));
        if (!File.Exists(romPath))
        {
            return;
        }

        var machine = OricMachine.Create(rom: File.ReadAllBytes(romPath));
        for (int i = 0; i < 200; i++) machine.StepFrame();

        string before = machine.ReadScreenText();
        Assert.Contains("Ready", before);
        Assert.DoesNotContain("8", before);

        machine.SetKey("A", true);
        for (int i = 0; i < 5; i++) machine.StepFrame();
        machine.SetKey("A", false);
        for (int i = 0; i < 5; i++) machine.StepFrame();

        string after = machine.ReadScreenText();
        Assert.Contains("A", after);
    }
}
