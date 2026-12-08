using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000BusTests
{
    [Fact]
    public void ResetOverlayMirrorsIplUpper64KiBAndHighIplReadDisablesIt()
    {
        byte[] ipl = new byte[X68000Profile.IplRomBytes];
        ipl[0x10000] = 0x12; ipl[0x10001] = 0x34; ipl[0x1FFFF] = 0x56;
        X68000Bus bus = CreateBus(ipl);

        Assert.True(bus.IplOverlayEnabled);
        Assert.Equal(0x12, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x34, bus.ReadByte(1, M68kFunctionCode.UserData));
        Assert.Equal(0x56, bus.ReadByte(0xFFFF, M68kFunctionCode.SupervisorProgram));
        Assert.Equal(0x12, bus.ReadByte(0xFF0000, M68kFunctionCode.SupervisorProgram));
        Assert.False(bus.IplOverlayEnabled);
        Assert.Equal(0, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void ResetOverlayWriteReachesUnderlyingRamAndGvramAliasesShare512K()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(0x100, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ReadByte(0x100, M68kFunctionCode.SupervisorData));
        _ = bus.ReadByte(0xFF0000, M68kFunctionCode.SupervisorProgram);
        Assert.Equal(0xA5, bus.ReadByte(0x100, M68kFunctionCode.UserData));

        bus.WriteByte(0xC00010, 0x7B, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x7B, bus.ReadByte(0xD80010, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0x01000000, 0xCC, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xCC, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void MapsCgromAndSramAndRestoresAllMemoryAndOverlay()
    {
        byte[] cgrom = new byte[X68000Profile.CgRomBytes]; cgrom[^1] = 0xC7;
        X68000Bus bus = CreateBus(cgRom: cgrom);
        bus.WriteWordBigEndian(0xED0000, 0x1234, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xC7, bus.ReadByte(0xFBFFFF, M68kFunctionCode.SupervisorProgram));
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xED0000, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0xE20000, 0x80, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0xE82200, 0x07C0, M68kFunctionCode.SupervisorData);
        X68000BusSnapshot snapshot = bus.Capture();
        _ = bus.ReadByte(0xFF0000, M68kFunctionCode.SupervisorProgram);
        bus.WriteByte(0xED0000, 0, M68kFunctionCode.SupervisorData);
        bus.Restore(snapshot);
        Assert.True(bus.IplOverlayEnabled);
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xED0000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x80, bus.Tvram[0x20000]);
        Assert.Equal(0x07C0, bus.TextPalette[0]);
    }

    [Fact]
    public void OddWordAccessRaisesConsumableBusError()
    {
        X68000Bus bus = CreateBus();
        _ = bus.ReadWordBigEndian(1, M68kFunctionCode.SupervisorData);
        Assert.True(bus.ConsumeBusError());
        Assert.False(bus.ConsumeBusError());
    }

    private static X68000Bus CreateBus(byte[]? ipl = null, byte[]? cgRom = null) =>
        new(X68000Profile.All[0], ipl ?? new byte[X68000Profile.IplRomBytes], cgRom ?? new byte[X68000Profile.CgRomBytes]);
}
