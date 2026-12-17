using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.MasterSystem.Tests;

public sealed class SmsMachineTests
{
    [Fact]
    public void RamMirroring_And_SegaMapperBanking_WorkCorrectly()
    {
        // Build a 64 KiB ROM (4 x 16 KiB banks), tagged with bank index at $0000 and $0400 of each bank
        byte[] rom = new byte[4 * 16 * 1024];
        for (int bank = 0; bank < 4; bank++)
        {
            rom[bank * 0x4000] = (byte)(0xA0 + bank);
            rom[bank * 0x4000 + 0x0400] = (byte)(0xB0 + bank);
        }

        SmsMachine machine = SmsMachine.Create(SmsMachine.SmsProfile, rom);
        SmsBus bus = machine.Bus;

        // Default mapping: bank 0 at $0000-$3FFF, bank 1 at $4000-$7FFF, bank 2 at $8000-$BFFF
        Assert.Equal(0xA0, bus.Read(0x0000));
        Assert.Equal(0xB0, bus.Read(0x0400));
        Assert.Equal(0xA1, bus.Read(0x4000));
        Assert.Equal(0xA2, bus.Read(0x8000));

        // 8 KiB RAM $C000-$DFFF mirrored to $E000-$FFFF
        bus.Write(0xC123, 0x5A);
        Assert.Equal(0x5A, bus.Read(0xC123));
        Assert.Equal(0x5A, bus.Read(0xE123));

        // Switch $0400-$3FFF to bank 3 ($FFFD); $0000-$03FF stays fixed to bank 0
        bus.Write(0xFFFD, 3);
        Assert.Equal(0xA0, bus.Read(0x0000));
        Assert.Equal(0xB3, bus.Read(0x0400));

        // Switch $4000-$7FFF to bank 2 ($FFFE) and $8000-$BFFF to bank 3 ($FFFF)
        bus.Write(0xFFFE, 2);
        bus.Write(0xFFFF, 3);
        Assert.Equal(0xA2, bus.Read(0x4000));
        Assert.Equal(0xA3, bus.Read(0x8000));

        // Enable cartridge RAM at $8000-$BFFF via $FFFC bit 3 (bank 0 then bank 1 via bit 2)
        bus.Write(0xFFFC, 0x08);
        bus.Write(0x8010, 0x11);
        Assert.Equal(0x11, bus.Read(0x8010));

        bus.Write(0xFFFC, 0x0C); // cart RAM bank 1
        bus.Write(0x8010, 0x22);
        Assert.Equal(0x22, bus.Read(0x8010));

        bus.Write(0xFFFC, 0x08); // back to bank 0
        Assert.Equal(0x11, bus.Read(0x8010));

        bus.Write(0xFFFC, 0x00); // disable cart RAM -> back to ROM bank 3
        Assert.Equal(0xA3, bus.Read(0x8000));
    }

    [Fact]
    public void CopierHeader_IsStripped_OnCartridgeLoad()
    {
        byte[] romWithHeader = new byte[512 + 16 * 1024];
        romWithHeader[0] = 0x99; // copier header byte
        romWithHeader[512] = 0xF3; // actual ROM byte 0 (DI)

        SmsMachine machine = SmsMachine.Create(SmsMachine.SmsProfile, romWithHeader);
        Assert.Equal(16 * 1024, machine.Bus.Cartridge.Length);
        Assert.Equal(0xF3, machine.Bus.Read(0x0000));
    }

    [Fact]
    public void Mode4Vdp_SmsCram_BgTilemap_Scroll_And_Sprites_RenderCorrectly()
    {
        SmsMachine machine = SmsMachine.Create(SmsMachine.SmsProfile);
        SmsBus bus = machine.Bus;

        // Enable display (R1 = 0x40), Name table at $3800 (R2 = 0x0E), SAT at $3F00 (R5 = 0x7E)
        WriteVdpReg(bus, 0, 0x04); // Mode 4
        WriteVdpReg(bus, 1, 0x40); // Display on
        WriteVdpReg(bus, 2, 0x0E); // Name table $3800
        WriteVdpReg(bus, 5, 0x7E); // SAT $3F00
        WriteVdpReg(bus, 6, 0x00); // Sprite patterns $0000
        WriteVdpReg(bus, 7, 0x00); // Backdrop index 0

        // Set SMS CRAM entry 1 = pure red (0x03 -> R=255, G=0, B=0) and sprite entry 17 (index 1 of sprite palette) = pure green (0x0C -> G=255)
        WriteCram(bus, 1, 0x03);
        WriteCram(bus, 17, 0x0C);

        // Tile 1 at $0020: row 0 all pixel color 1 (plane 0 = 0xFF, planes 1..3 = 0x00)
        WriteVram(bus, 0x0020, 0xFF);

        // Tile 2 at $0040: row 0 pixel 0 color 1 (plane 0 = 0x80)
        WriteVram(bus, 0x0040, 0x80);

        // Name table entry (0, 0) at $3800 -> tile 1
        WriteVram(bus, 0x3800, 0x01);
        WriteVram(bus, 0x3801, 0x00);

        // Sprite 0: Y=0 (appears at line 1), X=8, tile=2; Sprite 1: Y=$D0 terminator
        WriteVram(bus, 0x3F00, 0x00);
        WriteVram(bus, 0x3F01, 0xD0);
        WriteVram(bus, 0x3F80, 0x08);
        WriteVram(bus, 0x3F81, 0x02);

        machine.StepFrame();

        uint[] frame = new uint[SmsVdp.SmsFrameSize];
        long version = machine.CopyFrameTo(frame);
        Assert.True(version > 0);

        // Line 0, X=0..7 should be BG tile 1 color 1 (red)
        Assert.Equal(0xFFFF0000u, frame[0]);
        Assert.Equal(0xFFFF0000u, frame[7]);
        // Line 1, X=8 should be sprite 0 color 1 (green)
        Assert.Equal(0xFF00FF00u, frame[SmsVdp.SmsWidth + 8]);

        // Test horizontal scroll: shift screen right by 8 pixels (R8 = 8)
        WriteVdpReg(bus, 8, 8);
        machine.StepFrame();
        _ = machine.CopyFrameTo(frame);
        Assert.Equal(0xFFFF0000u, frame[8]);
    }

    [Fact]
    public void Mode4Vdp_SpriteOverflow_And_LineCounterIrq_WorkCorrectly()
    {
        SmsMachine machine = SmsMachine.Create(SmsMachine.SmsProfile);
        SmsBus bus = machine.Bus;

        WriteVdpReg(bus, 0, 0x14); // Mode 4 + IE1 (line IRQ enable)
        WriteVdpReg(bus, 1, 0x40); // Display on, IE0 off
        WriteVdpReg(bus, 5, 0x7E); // SAT $3F00
        WriteVdpReg(bus, 10, 5);   // Line counter reload = 5 (fires every 6 active lines)

        // Tile 1 row 0 = 0xFF
        WriteVram(bus, 0x0020, 0xFF);

        // Place 9 overlapping sprites at Y=0 (scanline 1), X=10 -> triggers both overflow (0x40) and collision (0x20)
        for (int i = 0; i < 9; i++)
        {
            WriteVram(bus, 0x3F00 + i, 0x00);
            WriteVram(bus, 0x3F80 + i * 2, 10);
            WriteVram(bus, 0x3F80 + i * 2 + 1, 1);
        }
        WriteVram(bus, 0x3F09, 0xD0);

        // Step 6 lines to trigger line IRQ (line 0..5)
        bus.Advance(SmsBus.CyclesPerLine * 6);
        Assert.True(bus.Vdp.LineIntPending);
        Assert.True(bus.Vdp.IntPending);

        byte status = bus.In(0xBF);
        Assert.NotEqual(0, status & 0x40); // Sprite overflow
        Assert.NotEqual(0, status & 0x20); // Sprite collision
        Assert.False(bus.Vdp.LineIntPending);
    }

    [Fact]
    public void GameGear_Cram12Bit_ViewportCrop_And_StartButton_WorkCorrectly()
    {
        SmsMachine machine = SmsMachine.Create(SmsMachine.GgProfile);
        SmsBus bus = machine.Bus;

        Assert.Equal((SmsVdp.GgWidth, SmsVdp.GgHeight), machine.FrameSize);
        Assert.Equal(0xC0, bus.In(0x00)); // Start released (bit 7 = 1), region export (bit 6 = 1)
        bus.SetPauseOrStart(true);
        Assert.Equal(0x40, bus.In(0x00)); // Start pressed (bit 7 = 0)

        WriteVdpReg(bus, 0, 0x04);
        WriteVdpReg(bus, 1, 0x40);
        WriteVdpReg(bus, 2, 0x0E); // Name table $3800

        // GG CRAM entry 1 = 0x0F00 (pure blue in ----BBBB GGGGRRRR -> low=0x00, high=0x0F)
        bus.Out(0xBF, 0x02); // CRAM addr 2 (entry 1 low byte)
        bus.Out(0xBF, 0xC0);
        bus.Out(0xBE, 0x00); // even byte latched
        bus.Out(0xBE, 0x0F); // odd byte commits entry 1

        // Tile 1 row 0 = color 1 across all 8 pixels
        WriteVram(bus, 0x0020, 0xFF);

        // Place tile 1 at (col=6, row=3) -> pixel (48, 24), which is (0, 0) in GG 160x144 viewport
        int entryOffset = (3 * 32 + 6) * 2;
        WriteVram(bus, 0x3800 + entryOffset, 0x01);
        WriteVram(bus, 0x3800 + entryOffset + 1, 0x00);

        machine.StepFrame();

        uint[] frame = new uint[SmsVdp.GgFrameSize];
        _ = machine.CopyFrameTo(frame);
        Assert.Equal(0xFF0000FFu, frame[0]); // Pure blue at GG (0, 0)
        Assert.Equal(0xFF000000u, frame[8]); // Black at GG (8, 0)
    }

    [Fact]
    public void Psg_And_ControllerPorts_BehaveAsExpected()
    {
        SmsMachine machine = SmsMachine.Create(SmsMachine.SmsProfile);
        SmsBus bus = machine.Bus;

        // Program SN76489 via $7F
        bus.Out(0x7F, 0x80);
        bus.Out(0x7F, 0x01);
        bus.Out(0x7F, 0x90);
        bus.Advance(4096);

        short[] samples = new short[256];
        int read = bus.ReadSamples(samples);
        Assert.True(read > 0);
        Assert.Contains(samples[..read], static s => s != 0);

        Assert.Equal(0xFF, bus.In(0xDC));
        Assert.Equal(0xFF, bus.In(0xDD));

        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);
        bus.SetFire2(1, true);
        bus.SetJoystick(2, JoystickButtons.Down | JoystickButtons.Left | JoystickButtons.Fire);
        bus.SetFire2(2, true);

        // $DC: P1 Up (bit 0), P1 Fire1 (bit 4), P1 Fire2 (bit 5), P2 Down (bit 7) cleared -> 0x4E
        Assert.Equal(0x4E, bus.In(0xDC));
        // $DD: P2 Left (bit 0), P2 Fire1 (bit 2), P2 Fire2 (bit 3) cleared -> 0xF2
        Assert.Equal(0xF2, bus.In(0xDD));
    }

    [Fact]
    public void FrameStepping_VblankIrq_Snapshot_And_Disassembly_WorkCorrectly()
    {
        byte[] rom = BuildVblankIrqRom();
        SmsMachine machine = SmsMachine.Create(SmsMachine.SmsProfile, rom);

        string disasm = machine.DisassembleAt(0x0000, 1);
        Assert.Contains("LD SP", disasm, StringComparison.OrdinalIgnoreCase);

        machine.StepFrame();
        Assert.Equal(1, machine.Cpu.GetRegister("A"));
        Assert.True(machine.Machine.TotalCpuCycles >= SmsBus.CyclesPerFrame);

        SmsSnapshot snapshot = machine.Capture();
        machine.StepFrame();
        Assert.Equal(2, machine.Cpu.GetRegister("A"));

        machine.Restore(snapshot);
        Assert.Equal(1, machine.Cpu.GetRegister("A"));
    }

    private static void WriteVdpReg(SmsBus bus, byte reg, byte value)
    {
        bus.Out(0xBF, value);
        bus.Out(0xBF, (byte)(0x80 | (reg & 0x0F)));
    }

    private static void WriteVram(SmsBus bus, int address, byte value)
    {
        bus.Out(0xBF, (byte)(address & 0xFF));
        bus.Out(0xBF, (byte)(0x40 | ((address >> 8) & 0x3F)));
        bus.Out(0xBE, value);
    }

    private static void WriteCram(SmsBus bus, int index, byte value)
    {
        bus.Out(0xBF, (byte)(index & 0x1F));
        bus.Out(0xBF, 0xC0);
        bus.Out(0xBE, value);
    }

    private static byte[] BuildVblankIrqRom()
    {
        byte[] rom = new byte[16 * 1024];
        // $0000: LD SP,$DFF0; IM 1; LD A,$20; OUT ($BF),A; LD A,$81; OUT ($BF),A; XOR A; EI; HALT; JR -3
        byte[] main =
        [
            0x31, 0xF0, 0xDF, // LD SP, $DFF0
            0xED, 0x56,       // IM 1
            0x3E, 0x20,       // LD A, $20 (IE0 = VBlank IRQ enable)
            0xD3, 0xBF,       // OUT ($BF), A
            0x3E, 0x81,       // LD A, $81
            0xD3, 0xBF,       // OUT ($BF), A
            0xAF,             // XOR A
            0xFB,             // EI
            0x76,             // HALT
            0x18, 0xFD        // JR -3
        ];
        main.CopyTo(rom, 0x0000);

        // $0038 (IM 1 IRQ): INC A; PUSH AF; IN A,($BF); POP AF; EI; RETI
        byte[] irq =
        [
            0x3C,             // INC A
            0xF5,             // PUSH AF
            0xDB, 0xBF,       // IN A, ($BF)
            0xF1,             // POP AF
            0xFB,             // EI
            0xED, 0x4D        // RETI
        ];
        irq.CopyTo(rom, 0x0038);

        return rom;
    }
}
