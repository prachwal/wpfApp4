using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.Machines.ColecoVision.Tests;

public sealed class ColecoVisionMachineTests
{
    [Fact]
    public void RamMirroring_And_BiosReadOnly_BehaveAsExpected()
    {
        byte[] bios = new byte[ColecoVisionBus.BiosSize];
        bios[0x0000] = 0x3E;
        bios[0x1FFF] = 0x76;

        ColecoVisionMachine machine = ColecoVisionMachine.Create(bios);
        ColecoVisionBus bus = machine.Bus;

        // $0000-$1FFF BIOS ROM is read-only
        Assert.Equal(0x3E, bus.Read(0x0000));
        Assert.Equal(0x76, bus.Read(0x1FFF));
        bus.Write(0x0000, 0x99);
        Assert.Equal(0x3E, bus.Read(0x0000));

        // $2000-$5FFF unmapped returns 0xFF
        bus.Write(0x3000, 0x42);
        Assert.Equal(0xFF, bus.Read(0x3000));

        // $6000-$7FFF 1 KiB RAM mirrored 8 times
        bus.Write(0x6123, 0xAB);
        Assert.Equal(0xAB, bus.Read(0x6123));
        Assert.Equal(0xAB, bus.Read(0x6523));
        Assert.Equal(0xAB, bus.Read(0x7123));
        Assert.Equal(0xAB, bus.Read(0x7D23));
    }

    [Fact]
    public void CartridgeLoading_And_Mirroring_WorkCorrectly()
    {
        ColecoVisionMachine machine = ColecoVisionMachine.Create();
        ColecoVisionBus bus = machine.Bus;

        Assert.False(bus.HasCartridge);
        Assert.Equal(0xFF, bus.Read(0x8000));

        byte[] rom16 = new byte[16 * 1024];
        rom16[0] = 0xAA;
        rom16[1] = 0x55;
        rom16[^1] = 0x7E;

        bus.InsertCartridge(rom16);
        Assert.True(bus.HasCartridge);
        Assert.Equal(0xAA, bus.Read(0x8000));
        Assert.Equal(0x55, bus.Read(0x8001));
        Assert.Equal(0x7E, bus.Read(0xBFFF));
        // Mirrored in upper 16 KiB ($C000-$FFFF)
        Assert.Equal(0xAA, bus.Read(0xC000));
        Assert.Equal(0x7E, bus.Read(0xFFFF));

        // ROM writes ignored
        bus.Write(0x8000, 0x00);
        Assert.Equal(0xAA, bus.Read(0x8000));

        bus.EjectCartridge();
        Assert.False(bus.HasCartridge);
        Assert.Equal(0xFF, bus.Read(0x8000));
    }

    [Fact]
    public void VdpPorts_A0ToBf_ReadWriteAndMirror()
    {
        ColecoVisionMachine machine = ColecoVisionMachine.Create();
        ColecoVisionBus bus = machine.Bus;

        // Write VDP register 7 = 0x04 via mirrored control port $BF / $A1
        bus.Out(0xBF, 0x04);
        bus.Out(0xA1, 0x87);
        Assert.Equal(0x04, bus.Vdp.Registers[7]);

        // Write VRAM address $0100 (write mode bit 6 = 1) and data 0x5A via $A0
        bus.Out(0xA1, 0x00);
        bus.Out(0xBF, 0x41);
        bus.Out(0xA0, 0x5A);

        // Read VRAM address $0100 back via $BE
        bus.Out(0xBF, 0x00);
        bus.Out(0xBF, 0x01);
        Assert.Equal(0x5A, bus.In(0xBE));
    }

    [Fact]
    public void PsgPorts_And_ControllerModes_BehaveAsExpected()
    {
        ColecoVisionMachine machine = ColecoVisionMachine.Create();
        ColecoVisionBus bus = machine.Bus;

        // Program SN76489 tone channel 0 (period = 0x010) and full volume (0x00)
        bus.Out(0xFF, 0x80);
        bus.Out(0xE0, 0x01);
        bus.Out(0xFF, 0x90);
        bus.Advance(4096);

        short[] samples = new short[256];
        int read = bus.ReadSamples(samples);
        Assert.True(read > 0);
        Assert.Contains(samples[..read], static s => s != 0);

        // Joystick mode ($C0-$DF)
        bus.Out(0xC0, 0x00);
        Assert.Equal(0xFF, bus.In(0xFC));
        Assert.Equal(0xFF, bus.In(0xFF));

        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);
        bus.SetJoystick(2, JoystickButtons.Left);
        Assert.Equal(0xBE, bus.In(0xFC)); // bit 0 (Up) and bit 6 (Fire) cleared
        Assert.Equal(0xF7, bus.In(0xFF)); // bit 3 (Left) cleared

        // Keypad mode ($80-$9F)
        bus.Out(0x80, 0x00);
        bus.SetKeypadDigit(1, '5');
        bus.SetFire2(1, true);
        Assert.Equal(0xB3, bus.In(0xFC)); // code 0x03 | Fire2 (bit 6 = 0)
    }

    [Fact]
    public void FrameStepping_VdpNmi_Snapshot_And_Disassembly_WorkCorrectly()
    {
        byte[] bios = BuildVblankNmiBios(enableIe0: true);
        ColecoVisionMachine machine = ColecoVisionMachine.Create(bios);

        string disasm = machine.DisassembleAt(0x0000, 1);
        Assert.Contains("LD SP", disasm, StringComparison.OrdinalIgnoreCase);

        // Step one frame -> VBlank fires NMI once, incrementing A from 0 to 1
        machine.StepFrame();
        Assert.Equal(1, machine.Cpu.GetRegister("A"));
        Assert.True(machine.Machine.TotalCpuCycles >= ColecoVisionBus.CyclesPerFrame);

        // Capture frame pixels and state snapshot
        uint[] frame = new uint[Tms9918a.FrameSize];
        long ver = machine.CopyFrameTo(frame);
        Assert.True(ver > 0);

        ColecoVisionSnapshot snapshot = machine.Capture();
        machine.StepFrame();
        Assert.Equal(2, machine.Cpu.GetRegister("A"));

        machine.Restore(snapshot);
        Assert.Equal(1, machine.Cpu.GetRegister("A"));

        // When IE0 (R1 bit 5) is disabled, VBlank must not trigger NMI
        ColecoVisionMachine noNmiMachine = ColecoVisionMachine.Create(BuildVblankNmiBios(enableIe0: false));
        noNmiMachine.StepFrame();
        Assert.Equal(0, noNmiMachine.Cpu.GetRegister("A"));
    }

    private static byte[] BuildVblankNmiBios(bool enableIe0)
    {
        byte[] bios = new byte[ColecoVisionBus.BiosSize];
        byte r1 = enableIe0 ? (byte)0xE0 : (byte)0xC0;

        // $0000: LD SP,$6200; LD A,r1; OUT ($BF),A; LD A,$81; OUT ($BF),A; XOR A; HALT; JR -3
        byte[] main =
        [
            0x31, 0x00, 0x62,       // LD SP, $6200
            0x3E, r1,               // LD A, r1
            0xD3, 0xBF,             // OUT ($BF), A
            0x3E, 0x81,             // LD A, $81
            0xD3, 0xBF,             // OUT ($BF), A
            0xAF,                   // XOR A
            0x76,                   // HALT
            0x18, 0xFD              // JR -3 (back to HALT)
        ];
        main.CopyTo(bios, 0x0000);

        // $0066 (NMI): PUSH AF; pop not needed -> use B/A directly: INC A; PUSH AF; IN A,($BF); POP AF; RETN
        byte[] nmi =
        [
            0x3C,                   // INC A
            0xF5,                   // PUSH AF
            0xDB, 0xBF,             // IN A, ($BF) - clear VDP status F
            0xF1,                   // POP AF
            0xED, 0x45              // RETN
        ];
        nmi.CopyTo(bios, 0x0066);

        return bios;
    }
}
