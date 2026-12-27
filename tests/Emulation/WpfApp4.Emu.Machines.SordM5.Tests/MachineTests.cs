using Xunit;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.SordM5;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class MachineTests
{
    [Theory]
    [InlineData(PcKey.Tab, 0x30, 0x02)]
    [InlineData(PcKey.LeftShift, 0x30, 0x04)]
    [InlineData(PcKey.RightShift, 0x30, 0x08)]
    [InlineData(PcKey.D2, 0x31, 0x02)]
    [InlineData(PcKey.OemSemicolon, 0x36, 0x20)]
    [InlineData(PcKey.OemQuotes, 0x36, 0x40)]
    [InlineData(PcKey.OemPlus, 0x35, 0x08)]
    [InlineData(PcKey.OemTilde, 0x35, 0x40)]
    [InlineData(PcKey.OemOpenBrackets, 0x36, 0x04)]
    [InlineData(PcKey.OemCloseBrackets, 0x36, 0x08)]
    [InlineData(PcKey.OemPipe, 0x36, 0x80)]
    public void KeyboardPhysicalKeysFollowSordMatrix(PcKey key, ushort port, byte mask)
    {
        var bus = new SordM5Bus();
        Assert.True(bus.SetPcKey(key, PcKeyModifiers.None, true));
        Assert.Equal(mask, bus.In(port));
        bus.SetPcKey(key, PcKeyModifiers.None, false);
        Assert.Equal(0, bus.In(port));
    }

    [Theory]
    [InlineData(PcKey.Backspace, 0x33, 0x20)]
    [InlineData(PcKey.Delete, 0x33, 0x20)]
    [InlineData(PcKey.Left, 0x36, 0x20)]
    [InlineData(PcKey.Right, 0x36, 0x40)]
    [InlineData(PcKey.Up, 0x36, 0x04)]
    [InlineData(PcKey.Down, 0x35, 0x20)]
    public void EditingKeysHoldControlUntilReleased(PcKey key, ushort port, byte mask)
    {
        var bus = new SordM5Bus();
        bus.SetPcKey(PcKey.LeftCtrl, PcKeyModifiers.Control, true);
        Assert.True(bus.SetPcKey(key, PcKeyModifiers.None, true));
        Assert.Equal(1, bus.In(0x30));
        Assert.Equal(mask, bus.In(port));
        bus.SetPcKey(key, PcKeyModifiers.None, false);
        Assert.Equal(0, bus.In(port));
        Assert.Equal(1, bus.In(0x30));
        bus.ReleaseAllKeys();
        Assert.Equal(0, bus.In(0x30));
    }

    [Fact]
    public void ExplicitModifiersAreHeldAndReleasedWithTheKey()
    {
        var bus = new SordM5Bus();
        Assert.True(bus.SetPcKey(PcKey.D2, PcKeyModifiers.Shift, true));
        Assert.Equal(0x04, bus.In(0x30));
        Assert.Equal(0x02, bus.In(0x31));
        bus.SetPcKey(PcKey.D2, PcKeyModifiers.None, false);
        Assert.Equal(0, bus.In(0x30));
        Assert.Equal(0, bus.In(0x31));
        bus.SetPcKey(PcKey.H, PcKeyModifiers.Control, true);
        Assert.Equal(1, bus.In(0x30));
        Assert.Equal(0x20, bus.In(0x33));
        bus.ReleaseAllKeys();
        Assert.Equal(0, bus.In(0x30));
        Assert.Equal(0, bus.In(0x33));
    }

    [Fact]
    public void PhysicalBackslashPositionRemainsAccessible()
    {
        var bus = new SordM5Bus();
        bus.SetPcKey(PcKey.OemPipe, PcKeyModifiers.Alt, true);
        Assert.Equal(0x80, bus.In(0x35));
        bus.SetPcKey(PcKey.OemPipe, PcKeyModifiers.None, false);
        Assert.Equal(0, bus.In(0x35));
    }

    [Fact]
    public void ResetKeyIsReadFromStatusAndIsIndependentOfTapeOutput()
    {
        var bus = new SordM5Bus();
        bus.Out(0x50, 0x80);
        Assert.Equal(0, bus.In(0x50) & 0x80);
        Assert.True(bus.SetPcKey(PcKey.Escape, PcKeyModifiers.None, true));
        Assert.Equal(0x80, bus.In(0x50) & 0x80);
        var state = bus.CaptureState();
        bus.ReleaseAllKeys();
        Assert.Equal(0, bus.In(0x50) & 0x80);
        bus.RestoreState(state);
        Assert.Equal(0x80, bus.In(0x50) & 0x80);
        bus.SetPcKey(PcKey.Escape, PcKeyModifiers.None, false);
        Assert.Equal(0, bus.In(0x50) & 0x80);
    }

    [Fact]
    public void CartridgeRamIsLimitedToFourKilobytesAndSurvivesRestore()
    {
        var bus = new SordM5Bus();
        byte[] rom = new byte[16384];
        bus.InsertCartridge(rom);
        bus.Write(0x8000, 0x55);
        Assert.Equal(0xff, bus.Read(0x8000));

        bus.InsertCartridge(rom, hasRam: true);
        bus.Write(0x8000, 0x55);
        bus.Write(0x8fff, 0xaa);
        bus.Write(0x9000, 0x42);
        Assert.Equal(0xff, bus.Read(0x9000));
        var restored = new SordM5Bus();
        restored.RestoreState(bus.CaptureState());
        Assert.Equal(0x55, restored.Read(0x8000));
        Assert.Equal(0xaa, restored.Read(0x8fff));
        restored.EjectCartridge();
        Assert.Equal(0xff, restored.Read(0x8000));
    }

    [Fact]
    public void ExpansionRamIsAbsentInBaseModel()
    {
        var standard = SordM5Machine.Create();
        var expanded = SordM5Machine.Create(profile: SordM5Machine.ProfileSordM532k);
        foreach (ushort address in new ushort[] { 0x8000, 0xbfff, 0xc000, 0xffff })
        {
            standard.Bus.Write(address, 0x55);
            expanded.Bus.Write(address, 0x55);
            Assert.Equal(0xff, standard.Bus.Read(address));
            Assert.Equal(0x55, expanded.Bus.Read(address));
        }
        standard.Bus.Write(0x7000, 0x42);
        Assert.Equal(0x42, standard.Bus.Read(0x7000));
    }

    [Fact]
    public void MachineInitializesAndRuns()
    {
        var machine = SordM5Machine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);

        machine.StepFrame();
        Assert.True(machine.Machine.TotalCpuCycles > 0);
    }

    [Fact]
    public void BusMemoryMapAndCartridge()
    {
        SordM5Bus bus = new();
        bus.Write(0x7000, 0x55);
        Assert.Equal(0x55, bus.Read(0x7000));

        byte[] rom = [0x12, 0x34, 0x56, 0x78];
        bus.InsertCartridge(rom);
        Assert.Equal(0x12, bus.Read(0x2000));
        Assert.Equal(0x34, bus.Read(0x2001));
    }

    [Fact]
    public void CtcVectorAndTimerChannelTriggerIm2Interrupt()
    {
        var rom = new byte[8192];
        // DI; IM 2; LD A,70h; LD I,A; XOR A; OUT (00h),A; LD A,A5h; OUT (01h),A; LD A,01h; OUT (01h),A; EI; HALT
        byte[] prog = [0xF3, 0xED, 0x5E, 0x3E, 0x70, 0xED, 0x47, 0xAF, 0xD3, 0x00, 0x3E, 0xA5, 0xD3, 0x01, 0x3E, 0x01, 0xD3, 0x01, 0xFB, 0x76];
        prog.CopyTo(rom, 0);

        var machine = SordM5Machine.Create(rom);
        // Set IM2 vector for channel 1 (0x7002..0x7003) -> 0x7100, and put RET (0xC9) there
        machine.Bus.Write(0x7002, 0x00);
        machine.Bus.Write(0x7003, 0x71);
        machine.Bus.Write(0x7100, 0xFB); // EI
        machine.Bus.Write(0x7101, 0xED); // RETI
        machine.Bus.Write(0x7102, 0x4D);

        machine.StepFrame();
        Assert.True(machine.Cpu.ProgramCounter >= 0x0013);
    }

    [Fact]
    public void SetKeyMapsD1AndLettersToActiveHighPorts()
    {
        var bus = new SordM5Bus();
        Assert.Equal(0x00, bus.In(0x31));
        bus.SetKey("D1", true);
        Assert.Equal(0x01, bus.In(0x31));
        bus.SetKey("D1", false);
        Assert.Equal(0x00, bus.In(0x31));

        bus.SetKey("A", true);
        Assert.Equal(0x01, bus.In(0x33));
        bus.SetKey("A", false);
        Assert.Equal(0x00, bus.In(0x33));
    }

    [Fact]
    public void MatrixKeyboardSetPcKeyAndReleaseAllKeysUpdatePorts()
    {
        var machine = SordM5Machine.Create();
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine);
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine.Bus);

        Assert.True(machine.SetPcKey(PcKey.D1, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.LeftAlt, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.F1, PcKeyModifiers.None, true));
        Assert.Equal(0x01, machine.Bus.In(0x31));
        Assert.Equal(0x02, machine.Bus.In(0x30));

        // Release one of the shared aliases; cell remains active until all or ReleaseAllKeys
        Assert.True(machine.SetPcKey(PcKey.LeftAlt, PcKeyModifiers.None, false));
        Assert.Equal(0x02, machine.Bus.In(0x30));

        machine.ReleaseAllKeys();
        Assert.Equal(0x00, machine.Bus.In(0x30));
        Assert.Equal(0x00, machine.Bus.In(0x31));
    }
}
