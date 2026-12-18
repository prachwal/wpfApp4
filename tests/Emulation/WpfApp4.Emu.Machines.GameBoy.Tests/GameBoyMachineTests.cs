using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class GameBoyMachineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BootHandoverLeavesExpandedLogoAndTrademarkInVram(bool isCgb)
    {
        var rom = CreateRom();
        rom[0x104] = 0xA5;
        var machine = new GameBoyMachine(rom, isCgb: isCgb);
        var bus = machine.Bus;
        Assert.Equal(0xCC, bus.Read(0x8010));
        Assert.Equal(0x00, bus.Read(0x8011));
        Assert.Equal(0xCC, bus.Read(0x8012));
        Assert.Equal(0x33, bus.Read(0x8014));
        Assert.Equal(0x3C, bus.Read(0x8190));
        Assert.Equal(0x42, bus.Read(0x8192));
        Assert.Equal(0, bus.Read(0x8193));
        if (!isCgb)
        {
            Assert.Equal(1, bus.Read(0x9904));
            Assert.Equal(12, bus.Read(0x990F));
            Assert.Equal(25, bus.Read(0x9910));
            Assert.Equal(13, bus.Read(0x9924));
            Assert.Equal(24, bus.Read(0x992F));
        }
        bus.Write(0xFF40, 0);
        bus.Write(0x8010, 0);
        machine.Reset();
        Assert.Equal(0xCC, bus.Read(0x8010));
    }

    [Fact]
    public void CgbSelectsDmgCompatibilityFromCartridgeHeader()
    {
        var rom = CreateRom();
        rom[0x143] = 0;
        var machine = new GameBoyMachine(rom, isCgb: true);
        Assert.True(machine.Bus.Ppu.DmgCompatibility);
        machine.Bus.Write(0xFF4F, 1);
        machine.Bus.Write(0xFF70, 5);
        Assert.Equal(0xFF, machine.Bus.Read(0xFF4F));
        Assert.Equal(0xFF, machine.Bus.Read(0xFF70));
        Assert.Equal(0, machine.Bus.Ppu.VramBank);
        Assert.Equal(1, machine.Bus.WramBank);

        rom[0x143] = 0x80;
        Assert.False(new GameBoyMachine(rom, isCgb: true).Bus.Ppu.DmgCompatibility);
    }

    [Fact]
    public void CpuExecutesCartridgeProgramAndTicksMachineDevices()
    {
        var rom = CreateRom();
        rom[0x100] = 0x3E; // LD A,$55
        rom[0x101] = 0x55;
        rom[0x102] = 0xEA; // LD ($C000),A
        rom[0x103] = 0x00;
        rom[0x104] = 0xC0;
        var machine = new GameBoyMachine(rom);

        Assert.Equal(8, machine.StepInstruction().Cycles);
        Assert.Equal(16, machine.StepInstruction().Cycles);
        Assert.Equal(0x55, machine.Bus.Read(0xC000));
        Assert.Equal(0x55, machine.Bus.Read(0xE000));
        Assert.Equal(24, machine.TotalTCycles);
    }

    [Fact]
    public void OamDmaCopies160BytesAndBlocksCpuBusUntilComplete()
    {
        var machine = new GameBoyMachine(CreateRom());
        machine.Bus.Write(0xFF40, 0); // LCD off, so OAM is readable afterwards
        for (var i = 0; i < 160; i++) machine.Bus.Write((ushort)(0xC000 + i), (byte)i);
        machine.Bus.Write(0xFF46, 0xC0);
        Assert.Equal(0xFF, machine.Bus.Read(0xC000));
        for (var i = 0; i < 164 * 4; i++) machine.Bus.TickTCycle();
        Assert.False(machine.Bus.DmaActive);
        Assert.Equal(0, machine.Bus.Read(0xFE00));
        Assert.Equal(159, machine.Bus.Read(0xFE9F));
        Assert.Equal(0, machine.Bus.Read(0xC000));
    }

    [Fact]
    public void OamDmaFromVramLeavesRomWramAndIoReadable()
    {
        var rom = CreateRom();
        rom[0x200] = 0x5A;
        var machine = new GameBoyMachine(rom);
        machine.Bus.Write(0xC000, 0x42);
        machine.Bus.Write(0xFF46, 0x80);

        Assert.Equal(0x5A, machine.Bus.Read(0x0200));
        Assert.Equal(0x42, machine.Bus.Read(0xC000));
        Assert.Equal(0xFC, machine.Bus.Read(0xFF47));
        Assert.Equal(0xFF, machine.Bus.Read(0x8000));
        Assert.Equal(0xFF, machine.Bus.Read(0xFE00));
    }

    [Fact]
    public void ResetLeavesTheStateTheDmgBootRomHandsOver()
    {
        var machine = new GameBoyMachine(CreateRom());
        machine.Bus.Write(0xFF40, 0);
        machine.Reset();

        Assert.Equal(0x91, machine.Bus.Read(0xFF40));
        Assert.Equal(0xFC, machine.Bus.Read(0xFF47));
        Assert.Equal(0xAB, machine.Bus.Read(0xFF04));
        Assert.Equal(0xE1, machine.Bus.Read(0xFF0F));
        Assert.Equal(0x77, machine.Bus.Read(0xFF24));
        Assert.Equal(0xF3, machine.Bus.Read(0xFF25));
        Assert.Equal(0x80, machine.Bus.Read(0xFF26) & 0x80);
    }

    [Fact]
    public void SnapshotRestoresCpuMemoryAndFrameState()
    {
        var machine = new GameBoyMachine(CreateRom());
        machine.Bus.Write(0xC123, 0xA7);
        machine.StepInstruction();
        var state = machine.Capture();
        machine.Bus.Write(0xC123, 0x11);
        machine.Restore(state);

        Assert.Equal(0xA7, machine.Bus.Read(0xC123));
        Assert.Equal(0x0101u, machine.Cpu.ProgramCounter);
        Assert.Equal(state.TotalTCycles, machine.TotalTCycles);
    }

    [Fact]
    public void RunFrame_AdvancesToNextPpuFrame()
    {
        var rom = CreateRom();
        rom[0x100] = 0xC3; // JP $0100
        rom[0x101] = 0x00;
        rom[0x102] = 0x01;
        var machine = new GameBoyMachine(rom);
        machine.Bus.Write(0xFF40, 0x91);

        var cycles = machine.RunFrame();

        Assert.Equal(1, machine.Bus.FrameNumber);
        Assert.InRange(cycles, 70_000, 70_500);
        Assert.Equal(cycles, machine.Bus.TotalTCycles);
    }

    [Fact]
    public void CgbMode_InitializesRegisterA11_And_DmgIgnoresCgbRegisters()
    {
        var dmg = new GameBoyMachine(CreateRom(), isCgb: false);
        var cgb = new GameBoyMachine(CreateRom(), isCgb: true);

        Assert.Equal(0x01, dmg.Cpu.GetRegister("A"));
        Assert.Equal(0x11, cgb.Cpu.GetRegister("A"));
        Assert.Equal(0xFF, dmg.Bus.Read(0xFF4F));
        Assert.Equal(0xFF, dmg.Bus.Read(0xFF70));
        Assert.Equal(0xFF, dmg.Bus.Read(0xFF4D));
        Assert.Equal(0xFF, dmg.Bus.Read(0xFF68));
        Assert.Equal(0xFF, dmg.Bus.Read(0xFF55));
    }

    [Fact]
    public void CgbWramBanking_Maps8BanksAndBank0To1AtD000()
    {
        var machine = new GameBoyMachine(CreateRom(), isCgb: true);
        machine.Bus.Write(0xC010, 0xAA); // fixed bank 0

        // Default bank 1 at $D000
        machine.Bus.Write(0xD010, 0x11);
        machine.Bus.Write(0xFF70, 0x03);
        Assert.Equal(0xF8 | 3, machine.Bus.Read(0xFF70));
        machine.Bus.Write(0xD010, 0x33);
        Assert.Equal(0x33, machine.Bus.Read(0xF010)); // echo RAM tracks switchable bank

        machine.Bus.Write(0xFF70, 0x07);
        machine.Bus.Write(0xD010, 0x77);

        // Writing 0 to SVBK maps bank 1 at $D000-$DFFF
        machine.Bus.Write(0xFF70, 0x00);
        Assert.Equal(0xF8, machine.Bus.Read(0xFF70));
        Assert.Equal(1, machine.Bus.WramBank);
        Assert.Equal(0x11, machine.Bus.Read(0xD010));
        Assert.Equal(0x11, machine.Bus.Read(0xF010));
        Assert.Equal(0xAA, machine.Bus.Read(0xC010));

        machine.Bus.Write(0xFF70, 0x03);
        Assert.Equal(0x33, machine.Bus.Read(0xD010));
        machine.Bus.Write(0xFF70, 0x07);
        Assert.Equal(0x77, machine.Bus.Read(0xD010));
    }

    [Fact]
    public void CgbVramBanking_SwitchesTwo8KiBBanks()
    {
        var machine = new GameBoyMachine(CreateRom(), isCgb: true);
        machine.Bus.Write(0xFF40, 0x00); // LCD off

        machine.Bus.Write(0xFF4F, 0x00);
        Assert.Equal(0xFE, machine.Bus.Read(0xFF4F));
        machine.Bus.Write(0x8000, 0x12);

        machine.Bus.Write(0xFF4F, 0x01);
        Assert.Equal(0xFF, machine.Bus.Read(0xFF4F));
        machine.Bus.Write(0x8000, 0x34);

        machine.Bus.Write(0xFF4F, 0x00);
        Assert.Equal(0x12, machine.Bus.Read(0x8000));
        machine.Bus.Write(0xFF4F, 0x01);
        Assert.Equal(0x34, machine.Bus.Read(0x8000));
    }

    [Fact]
    public void CgbDoubleSpeed_TogglesOnStopWhenKey1Armed_AndDoublesCpuToDeviceRatio()
    {
        var rom = CreateRom();
        // LD A,$01; LDH ($4D),A; STOP; NOP; JR -2 (infinite loop)
        byte[] program =
        [
            0x3E, 0x01,
            0xE0, 0x4D,
            0x10, 0x00,
            0x00,
            0x18, 0xFE
        ];
        Array.Copy(program, 0, rom, 0x0100, program.Length);

        var machine = new GameBoyMachine(rom, isCgb: true);
        machine.Bus.Write(0xFF40, 0x91);

        machine.StepInstruction(); // LD A,$01
        machine.StepInstruction(); // LDH ($4D),A
        Assert.Equal(0x7F, machine.Bus.Read(0xFF4D));

        var stopResult = machine.StepInstruction(); // STOP -> switches speed, does not halt
        Assert.False(stopResult.Halted);
        Assert.False(machine.Cpu.Stopped);
        Assert.True(machine.Bus.DoubleSpeed);
        Assert.Equal(0xFE, machine.Bus.Read(0xFF4D));

        var cycles = machine.RunFrame();
        Assert.Equal(1, machine.Bus.FrameNumber);
        Assert.InRange(cycles, 140_000, 141_000);
        Assert.Equal(cycles, machine.Bus.TotalTCycles);

        var timerBefore = machine.Bus.Timer.Divider;
        var dotBefore = machine.Bus.Ppu.Line * 456 + machine.Bus.Ppu.Dot;
        machine.Bus.AdvanceTCycles(10_000);
        var timerDelta = (ushort)(machine.Bus.Timer.Divider - timerBefore);
        var dotDelta = (machine.Bus.Ppu.Line * 456 + machine.Bus.Ppu.Dot) - dotBefore;
        Assert.Equal(5_000, timerDelta);
        Assert.Equal(5_000, dotDelta);
    }

    [Fact]
    public void CgbGdma_CopiesBlocksImmediatelyToActiveVramBank()
    {
        var rom = CreateRom();
        for (var i = 0; i < 32; i++) rom[0x0200 + i] = (byte)(0xA0 + i);
        var machine = new GameBoyMachine(rom, isCgb: true);
        machine.Bus.Write(0xFF40, 0x00); // LCD off
        machine.Bus.Write(0xFF4F, 0x01); // VRAM bank 1

        machine.Bus.Write(0xFF51, 0x02);
        machine.Bus.Write(0xFF52, 0x00); // Source $0200
        machine.Bus.Write(0xFF53, 0x01);
        machine.Bus.Write(0xFF54, 0x00); // Dest $8100
        machine.Bus.Write(0xFF55, 0x01); // GDMA: 2 blocks (32 bytes)

        Assert.Equal(0xFF, machine.Bus.Read(0xFF55));
        Assert.Equal(0xA0, machine.Bus.Read(0x8100));
        Assert.Equal(0xBF, machine.Bus.Read(0x811F));

        machine.Bus.Write(0xFF4F, 0x00);
        Assert.Equal(0x00, machine.Bus.Read(0x8100)); // Bank 0 untouched
    }

    [Fact]
    public void CgbHdma_TransfersOneBlockPerHBlankAndCanBeCancelled()
    {
        var machine = new GameBoyMachine(CreateRom(), isCgb: true);
        machine.Bus.Write(0xFF40, 0x91);
        for (var i = 0; i < 48; i++) machine.Bus.Write((ushort)(0xC100 + i), (byte)(0x50 + i));

        machine.Bus.Write(0xFF51, 0xC1);
        machine.Bus.Write(0xFF52, 0x00);
        machine.Bus.Write(0xFF53, 0x02);
        machine.Bus.Write(0xFF54, 0x00); // Dest $8200
        machine.Bus.Write(0xFF55, 0x82); // HDMA: 3 blocks (48 bytes)

        Assert.True(machine.Bus.HdmaActive);
        Assert.Equal(0x02, machine.Bus.Read(0xFF55));

        // Advance one scanline (456 T-cycles) -> enters Mode 0 once, copies 16 bytes
        machine.Bus.AdvanceTCycles(456);
        Assert.True(machine.Bus.HdmaActive);
        Assert.Equal(0x01, machine.Bus.Read(0xFF55));
        Assert.Equal(0x50, machine.Bus.Read(0x8200));
        Assert.Equal(0x5F, machine.Bus.Read(0x820F));
        Assert.Equal(0x00, machine.Bus.Read(0x8210));

        // Cancel remaining HDMA by writing bit 7 = 0
        machine.Bus.Write(0xFF55, 0x00);
        Assert.False(machine.Bus.HdmaActive);
        Assert.Equal(0x81, machine.Bus.Read(0xFF55));

        machine.Bus.AdvanceTCycles(456);
        Assert.Equal(0x00, machine.Bus.Read(0x8210));
    }

    [Fact]
    public void CgbSnapshot_RoundTripsCgbBanksSpeedAndPalettes()
    {
        var machine = new GameBoyMachine(CreateRom(), isCgb: true);
        machine.Bus.Write(0xFF70, 0x05);
        machine.Bus.Write(0xD005, 0x7E);
        machine.Bus.Write(0xFF4F, 0x01);
        machine.Bus.Write(0x8005, 0x99);
        machine.Bus.Write(0xFF4D, 0x01);
        machine.Bus.TryPerformSpeedSwitch();

        var snapshot = machine.Capture();

        var restored = new GameBoyMachine(CreateRom(), isCgb: true);
        restored.Restore(snapshot);

        Assert.True(restored.Bus.DoubleSpeed);
        Assert.Equal(5, restored.Bus.WramBank);
        Assert.Equal(0x7E, restored.Bus.Read(0xD005));
        Assert.Equal(1, restored.Bus.Ppu.VramBank);
        Assert.Equal(0x99, restored.Bus.Read(0x8005));
    }

    private static byte[] CreateRom()
    {
        var rom = new byte[0x8000];
        rom[0x143] = 0x80;
        rom[0x147] = 0;
        rom[0x148] = 0;
        rom[0x149] = 0;
        return rom;
    }
}
