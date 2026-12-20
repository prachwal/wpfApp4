using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoMachineTests
{
    [Fact]
    public void PcKeyboardMapsSingleKeyAndShiftChordsAndReleasesAll()
    {
        CoCoMachine machine = CoCoMachine.Create();

        Assert.True(machine.SetPcKey(PcKey.A, PcKeyModifiers.None, true));
        Assert.True(machine.Bus.IsKeyPressed(CoCoKey.A));
        Assert.True(machine.SetPcKey(PcKey.A, PcKeyModifiers.None, false));
        Assert.False(machine.Bus.IsKeyPressed(CoCoKey.A));

        Assert.True(machine.SetPcKey(PcKey.D2, PcKeyModifiers.Shift, true));
        Assert.True(machine.Bus.IsKeyPressed(CoCoKey.At));
        Assert.True(machine.SetPcKey(PcKey.D2, PcKeyModifiers.None, false));
        Assert.False(machine.Bus.IsKeyPressed(CoCoKey.At));

        Assert.True(machine.SetPcKey(PcKey.D6, PcKeyModifiers.Shift, true));
        Assert.True(machine.Bus.IsKeyPressed(CoCoKey.D6));
        Assert.True(machine.Bus.IsKeyPressed(CoCoKey.Shift));
        machine.ReleaseAllKeys();
        Assert.False(machine.Bus.IsKeyPressed(CoCoKey.D6));
        Assert.False(machine.Bus.IsKeyPressed(CoCoKey.Shift));
    }

    [Fact]
    public void PcKeyboardMapsSystemKeysAndBusReleaseClearsLegacyKeys()
    {
        CoCoBus bus = new();
        Assert.True(bus.SetPcKey(PcKey.LeftAlt, PcKeyModifiers.Alt, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.Break));
        Assert.True(bus.SetPcKey(PcKey.LeftMeta, PcKeyModifiers.Meta, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.Clear));
        bus.SetKey(CoCoKey.Z, true);

        bus.ReleaseAllKeys();

        Assert.False(bus.IsKeyPressed(CoCoKey.Break));
        Assert.False(bus.IsKeyPressed(CoCoKey.Clear));
        Assert.False(bus.IsKeyPressed(CoCoKey.Z));
    }

    [Fact]
    public void Mc6847_Alphanumeric_And_Semigraphics4And6_RenderCorrectly()
    {
        CoCoMachine machine = CoCoMachine.Create(CoCoMachine.CoCoProfile);
        CoCoBus bus = machine.Bus;

        // Set SAM display offset to $0400 (F1 = 1 via $FFC9)
        bus.Write(0xFFC9, 0);
        Assert.Equal(0x0400, bus.DisplayBaseAddress);

        // Configure PIA2 Port B ($FF22) as output for bits 7..3 (VDG mode)
        bus.Write(0xFF23, 0x00); // select DDRB
        bus.Write(0xFF22, 0xFF); // all outputs
        bus.Write(0xFF23, 0x04); // select ORB

        // Alphanumeric mode ($00), normal 'A' ($41) at cell (0,0) and inverse 'A' ($01) at cell (1,0)
        bus.Write(0xFF22, 0x00);
        bus.Write(0x0400, 0x41);
        bus.Write(0x0401, 0x01);
        bus.Write(0x0402, 0x60); // normal space

        machine.StepFrame();
        uint[] frame = new uint[Mc6847Vdg.FrameSize];
        long version = machine.CopyFrameTo(frame);
        Assert.True(version > 0);

        // Cell (0,0) top row (y=0) is green background; inside glyph 'A' row 0 (y=2) x=1 is background, x=2..4 is dark green fg
        Assert.Equal(0xFF07E807u, frame[0]);
        Assert.Equal(0xFF003000u, frame[2 * Mc6847Vdg.FrameWidth + 2]);
        // Cell (1,0) inverse 'A': top row is dark green, glyph pixels are bright green
        Assert.Equal(0xFF003000u, frame[8]);
        Assert.Equal(0xFF07E807u, frame[2 * Mc6847Vdg.FrameWidth + 10]);

        // Verify ReadScreenText cells in alphanumeric mode
        Assert.Equal(32, machine.Columns);
        Assert.Equal(16, machine.Rows);
        Assert.Equal((byte)'A', machine.TextCells[0]);
        Assert.Equal((byte)'A', machine.TextCells[1]);
        Assert.Equal((byte)' ', machine.TextCells[2]);

        // Semigraphics 4: ~A/G=0, ~INT/EXT=0, cell bit 7 = 1; bits 6..4 = color 2 (blue), bits 3..0 = 0x0A (top-left + bottom-left)
        bus.Write(0xFF22, 0x00);
        bus.Write(0x0400, 0x80 | (2 << 4) | 0x0A);
        machine.StepFrame();
        _ = machine.CopyFrameTo(frame);
        Assert.Equal(0xFF2020F5u, frame[0]);                              // top-left quadrant ON (blue)
        Assert.Equal(0xFF000000u, frame[4]);                              // top-right quadrant OFF (black)
        Assert.Equal(0xFF2020F5u, frame[6 * Mc6847Vdg.FrameWidth + 0]);   // bottom-left quadrant ON (blue)
        Assert.Equal(0xFF000000u, frame[6 * Mc6847Vdg.FrameWidth + 4]);   // bottom-right quadrant OFF (black)

        // Semigraphics 6: ~A/G=0, ~INT/EXT=1 ($10), cell bit 7 = 1, bit 6 = 1 (red in CSS=0), bits 5..0 = 0x24 (top-left + middle-right)
        bus.Write(0xFF22, Mc6847Vdg.MaskGm0);
        bus.Write(0x0400, 0x80 | 0x40 | 0x24);
        machine.StepFrame();
        _ = machine.CopyFrameTo(frame);
        Assert.Equal(0xFFE82020u, frame[0]);                              // top-left ON (red)
        Assert.Equal(0xFF000000u, frame[4]);                              // top-right OFF
        Assert.Equal(0xFF000000u, frame[4 * Mc6847Vdg.FrameWidth + 0]);   // middle-left OFF
        Assert.Equal(0xFFE82020u, frame[4 * Mc6847Vdg.FrameWidth + 4]);   // middle-right ON (red)
    }

    [Theory]
    [InlineData(Mc6847Vdg.ModePmode0, 0x80, 0xFF07E807u, 0xFF000000u, 2)]
    [InlineData(Mc6847Vdg.ModePmode1, 0xE4, 0xFFE82020u, 0xFF2020F5u, 2)]
    [InlineData(Mc6847Vdg.ModePmode2, 0x80, 0xFF07E807u, 0xFF000000u, 2)]
    [InlineData(Mc6847Vdg.ModePmode3, 0xE4, 0xFFE82020u, 0xFF2020F5u, 2)]
    [InlineData(Mc6847Vdg.ModePmode4, 0x80, 0xFF07E807u, 0xFF000000u, 1)]
    public void Mc6847_Pmode0Through4_RenderExpectedPixels(
        byte modeRegister,
        byte firstByte,
        uint expectedPixel0,
        uint expectedNextPixel,
        int firstPixelWidth)
    {
        CoCoMachine machine = CoCoMachine.Create(CoCoMachine.CoCoProfile);
        CoCoBus bus = machine.Bus;

        // SAM display offset = $0E00 (F0=1 $FFC7, F1=1 $FFC9, F2=1 $FFCB -> 0x0E00)
        bus.Write(0xFFC7, 0);
        bus.Write(0xFFC9, 0);
        bus.Write(0xFFCB, 0);
        Assert.Equal(0x0E00, bus.DisplayBaseAddress);

        bus.Write(0xFF23, 0x00);
        bus.Write(0xFF22, 0xFF);
        bus.Write(0xFF23, 0x04);
        bus.Write(0xFF22, modeRegister);
        bus.Write(0x0E00, firstByte);

        machine.StepFrame();
        uint[] frame = new uint[Mc6847Vdg.FrameSize];
        _ = machine.CopyFrameTo(frame);

        Assert.Equal(0, machine.Columns);
        Assert.Equal(expectedPixel0, frame[0]);
        Assert.Equal(expectedNextPixel, frame[firstPixelWidth]);
    }

    [Fact]
    public void SamRegisters_ControlDisplayOffset_Page1_And_MapType()
    {
        CoCoMachine machine = CoCoMachine.Create(CoCoMachine.CoCoProfile);
        CoCoBus bus = machine.Bus;

        // Write SAM display offset bits F0..F6 ($FFC6-$FFD3): set F0 ($FFC7) and F3 ($FFCD) => offset = (1 | 8) = 9 => $1200
        bus.Write(0xFFC7, 0);
        bus.Write(0xFFCD, 0);
        Assert.Equal(9, bus.SamDisplayOffset);
        Assert.Equal(0x1200, bus.DisplayBaseAddress);

        // Clear F0 ($FFC6) => offset = 8 => $1000
        bus.Write(0xFFC6, 0);
        Assert.Equal(0x1000, bus.DisplayBaseAddress);

        // Test Page 1 ($FFD5) swapping $0000-$7FFF to upper 32 KiB RAM on 64K CoCo (M1=1 via $FFDD)
        bus.Write(0x0100, 0x11);
        bus.Write(0xFFDD, 0); // M1 = 1 (64K mode)
        bus.Write(0xFFD5, 0); // P1 = 1
        Assert.True(bus.SamPage1);
        bus.Write(0x0100, 0x22);
        bus.Write(0xFFD4, 0); // P1 = 0
        Assert.Equal(0x11, bus.Read(0x0100));

        // Test Map Type 1 ($FFDF) exposing upper RAM at $8000-$FEFF (overriding ROM/cartridge)
        bus.Write(0xFFDF, 0);
        Assert.True(bus.SamMapType1);
        Assert.Equal(0x22, bus.Read(0x8100)); // written earlier via Page 1 at $0100
        bus.Write(0x8100, 0x7A);
        Assert.Equal(0x7A, bus.Read(0x8100));

        bus.Write(0xFFDE, 0); // TY = 0
        Assert.False(bus.SamMapType1);
        Assert.Equal(0xFF, bus.Read(0x8100)); // no system ROM loaded
    }

    [Fact]
    public void Pia1_KeyboardMatrix_And_Joystick_DifferBetweenCoCoAndDragon32()
    {
        // On CoCo: key 'A' is at row 0 (PA0), col 1 (PB1)
        CoCoMachine coco = CoCoMachine.Create(CoCoMachine.CoCoProfile);
        SetupPia1Keyboard(coco.Bus);
        coco.Bus.SetKey(CoCoKey.A, true);
        coco.Bus.Write(0xFF02, 0xFD); // drive PB1 low
        byte cocoRowA = coco.Bus.Read(0xFF00);
        Assert.Equal(0, cocoRowA & 0x01); // PA0 low on CoCo

        // On Dragon 32: key 'A' is at row 2 (PA2), col 1 (PB1)
        CoCoMachine dragon = CoCoMachine.Create(CoCoMachine.Dragon32Profile);
        Assert.Equal(CoCoBus.Dragon32RamSize, dragon.Bus.RamSize);
        Assert.True(dragon.Bus.IsDragon32);
        SetupPia1Keyboard(dragon.Bus);
        dragon.Bus.SetKey(CoCoKey.A, true);
        dragon.Bus.Write(0xFF02, 0xFD); // drive PB1 low
        byte dragonRowA = dragon.Bus.Read(0xFF00);
        Assert.Equal(0, dragonRowA & 0x04); // PA2 low on Dragon 32
        Assert.NotEqual(0, dragonRowA & 0x01);

        // Joystick fire button + analog comparator test
        coco.Bus.ClearKeys();
        coco.Bus.Write(0xFF02, 0xFF);
        coco.Bus.SetJoystick(1, JoystickButtons.Right | JoystickButtons.Fire);
        // Set PIA2 Port A ($FF20) as output with DAC = 32 (0x80) -> Right (63) >= 32 -> PA7 = 1, Fire -> PA0 = 0
        coco.Bus.Write(0xFF21, 0x00);
        coco.Bus.Write(0xFF20, 0xFC);
        coco.Bus.Write(0xFF21, 0x04);
        coco.Bus.Write(0xFF20, 0x80);
        byte joyRead = coco.Bus.Read(0xFF00);
        Assert.Equal(0, joyRead & 0x01);    // Fire pressed -> PA0 low
        Assert.NotEqual(0, joyRead & 0x80); // Axis Right (63) >= DAC (32) -> PA7 high

        // Left (0) < DAC (32) -> PA7 = 0
        coco.Bus.SetJoystick(1, JoystickButtons.Left);
        joyRead = coco.Bus.Read(0xFF00);
        Assert.Equal(0, joyRead & 0x80);
    }

    [Fact]
    public void Pia2_SixBitDac_And_SingleBitSound_GenerateAudioSamples()
    {
        CoCoMachine machine = CoCoMachine.Create(CoCoMachine.CoCoProfile);
        CoCoBus bus = machine.Bus;

        // Configure PIA2 Port A ($FF20) bits 7..2 output, and enable CB2 SNDEN ($FF23 = $3C -> manual output high)
        bus.Write(0xFF21, 0x00);
        bus.Write(0xFF20, 0xFC);
        bus.Write(0xFF21, 0x04);
        bus.Write(0xFF23, 0x3C); // CB2 output high (SNDEN = true)
        Assert.True(bus.DacEnabled);

        // Write max DAC value (63 -> 0xFC) and advance
        bus.Write(0xFF20, 0xFC);
        bus.Advance(2048);

        short[] samples = new short[256];
        int read = bus.ReadSamples(samples);
        Assert.True(read > 0);
        Assert.Contains(samples[..read], static s => s > 0);
    }

    [Fact]
    public void CartridgeSlot_FrameStepping_VsyncIrq_Snapshot_And_Disassembly_WorkCorrectly()
    {
        byte[] cart = BuildVsyncIrqCartridge();
        CoCoMachine machine = CoCoMachine.Create(CoCoMachine.CoCoProfile, cart);

        string disasm = machine.DisassembleAt(0xC000, 1);
        Assert.Contains("LDS", disasm, StringComparison.OrdinalIgnoreCase);

        machine.StepFrame();
        Assert.True(machine.Bus.Read(0x0050) >= 1);
        Assert.True(machine.Machine.TotalCpuCycles >= CoCoBus.CyclesPerFrame);

        byte countAfterFrame1 = machine.Bus.Read(0x0050);
        CoCoSnapshot snapshot = machine.Capture();

        machine.StepFrame();
        Assert.True(machine.Bus.Read(0x0050) > countAfterFrame1);

        machine.Restore(snapshot);
        Assert.Equal(countAfterFrame1, machine.Bus.Read(0x0050));
    }

    private static void SetupPia1Keyboard(CoCoBus bus)
    {
        bus.Write(0xFF01, 0x00); // DDRA
        bus.Write(0xFF00, 0x00); // Port A inputs
        bus.Write(0xFF01, 0x04); // ORA
        bus.Write(0xFF03, 0x00); // DDRB
        bus.Write(0xFF02, 0xFF); // Port B outputs
        bus.Write(0xFF03, 0x04); // ORB
    }

    private static byte[] BuildVsyncIrqCartridge()
    {
        byte[] rom = new byte[16 * 1024];
        // $C000:
        //   LDS #$03FF      (10 CE 03 FF)
        //   CLR $0050       (7F 00 50)
        //   LDA #$05        (86 05)   ; CRB: select ORB (bit2=1) + enable CB1 IRQ (bit0=1), falling edge (bit1=0)
        //   STA $FF03       (B7 FF 03)
        //   LDA $FF02       (B6 FF 02) ; clear any pending CB1 flag
        //   ANDCC #$EF      (1C EF)   ; enable IRQ (clear I flag)
        // loop:
        //   BRA loop        (20 FE)
        byte[] main =
        [
            0x10, 0xCE, 0x03, 0xFF,
            0x7F, 0x00, 0x50,
            0x86, 0x05,
            0xB7, 0xFF, 0x03,
            0xB6, 0xFF, 0x02,
            0x1C, 0xEF,
            0x20, 0xFE
        ];
        main.CopyTo(rom, 0x0000);

        // IRQ handler at $C040:
        //   INC $0050       (7C 00 50)
        //   LDA $FF02       (B6 FF 02) ; acknowledge PIA1 CB1 VSYNC IRQ
        //   RTI             (3B)
        byte[] irq =
        [
            0x7C, 0x00, 0x50,
            0xB6, 0xFF, 0x02,
            0x3B
        ];
        irq.CopyTo(rom, 0x0040);

        // Hardware vectors at $FFF0-$FFFF (offset $3FF0-$3FFF in 16K cart)
        // IRQ vector ($FFF8-$FFF9 -> offset $3FF8) = $C040
        rom[0x3FF8] = 0xC0;
        rom[0x3FF9] = 0x40;
        // RESET vector ($FFFE-$FFFF -> offset $3FFE) = $C000
        rom[0x3FFE] = 0xC0;
        rom[0x3FFF] = 0x00;

        return rom;
    }

    [Fact]
    public void CoCoProfile_BootsWithBasicAndExtBasicRoms_WhenPresent()
    {
        string cocoRomsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "coco"));
        string basPath = Path.Combine(cocoRomsDir, "bas13.rom");
        string extPath = Path.Combine(cocoRomsDir, "extbas11.rom");
        if (!File.Exists(basPath) || !File.Exists(extPath))
        {
            return;
        }

        byte[] rom16K = new byte[CoCoBus.SystemRomSize];
        File.ReadAllBytes(extPath).CopyTo(rom16K, 0);
        File.ReadAllBytes(basPath).CopyTo(rom16K, 0x2000);

        CoCoMachine machine = CoCoMachine.Create(CoCoMachine.CoCoProfile, systemRom: rom16K);
        for (int i = 0; i < 120; i++)
        {
            machine.StepFrame();
        }

        string text = System.Text.Encoding.ASCII.GetString(machine.TextCells);
        byte m0400 = machine.Bus.Read(0x0400);
        Assert.True(text.Contains("EXTENDED COLOR BASIC", StringComparison.Ordinal), $"DisplayBase=0x{machine.Bus.DisplayBaseAddress:X4}, Sam=0x{machine.Bus.SamRegister:X4}, Page1={machine.Bus.SamPage1}, Map1={machine.Bus.SamMapType1}, R0400=0x{m0400:X2}, PC=0x{machine.Cpu.ProgramCounter:X4}, Text={text[..64]}");
        Assert.Contains("OK", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CoCoMachine.CoCoProfile)]
    [InlineData(CoCoMachine.Dragon32Profile)]
    public void CoCoKeyboardMapper_MapsUnshiftedAndShiftedPcKeysAccurately(string profile)
    {
        CoCoMachine machine = CoCoMachine.Create(profile);
        CoCoBus bus = machine.Bus;

        // Unshifted keys must NOT assert CoCoKey.Shift
        Assert.True(machine.SetPcKey(PcKey.D7, PcKeyModifiers.None, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.D7));
        Assert.False(bus.IsKeyPressed(CoCoKey.Shift));
        Assert.True(machine.SetPcKey(PcKey.D7, PcKeyModifiers.None, false));

        Assert.True(machine.SetPcKey(PcKey.Space, PcKeyModifiers.None, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.Space));
        Assert.False(bus.IsKeyPressed(CoCoKey.Shift));
        Assert.True(machine.SetPcKey(PcKey.Space, PcKeyModifiers.None, false));

        // '=' (unshifted OemPlus) -> CoCo Shift + Minus
        Assert.True(machine.SetPcKey(PcKey.OemPlus, PcKeyModifiers.None, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.Minus));
        Assert.True(bus.IsKeyPressed(CoCoKey.Shift));
        Assert.True(machine.SetPcKey(PcKey.OemPlus, PcKeyModifiers.None, false));
        Assert.False(bus.IsKeyPressed(CoCoKey.Shift));

        // '+' (Shift + OemPlus) -> CoCo Shift + Semicolon
        Assert.True(machine.SetPcKey(PcKey.LeftShift, PcKeyModifiers.Shift, true));
        Assert.True(machine.SetPcKey(PcKey.OemPlus, PcKeyModifiers.Shift, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.Semicolon));
        Assert.True(bus.IsKeyPressed(CoCoKey.Shift));
        Assert.True(machine.SetPcKey(PcKey.OemPlus, PcKeyModifiers.Shift, false));

        // '@' (Shift + D2) -> CoCo At WITHOUT Shift
        Assert.True(machine.SetPcKey(PcKey.D2, PcKeyModifiers.Shift, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.At));
        Assert.False(bus.IsKeyPressed(CoCoKey.Shift));
        Assert.True(machine.SetPcKey(PcKey.D2, PcKeyModifiers.Shift, false));
        Assert.True(bus.IsKeyPressed(CoCoKey.Shift)); // LeftShift restored

        // ':' (Shift + OemSemicolon) -> CoCo Colon WITHOUT Shift
        Assert.True(machine.SetPcKey(PcKey.OemSemicolon, PcKeyModifiers.Shift, true));
        Assert.True(bus.IsKeyPressed(CoCoKey.Colon));
        Assert.False(bus.IsKeyPressed(CoCoKey.Shift));
        machine.ReleaseAllKeys();
        Assert.False(bus.IsKeyPressed(CoCoKey.Shift));
    }
}
