using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.MegaDrive;

namespace WpfApp4.Emu.Machines.MegaDrive.Tests;

public sealed class MegaDriveBusTests
{
    [Fact]
    public void ResetVectorsFetchFromCartridgeAndExecuteFirstInstruction()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        byte[] rom = CreateRom();
        bus.InsertCartridge(rom);
        Assert.Equal(0x00FF0000u, (uint)(bus.ReadWordBigEndian(0, M68kFunctionCode.SupervisorData) << 16 | bus.ReadWordBigEndian(2, M68kFunctionCode.SupervisorData)));
        Assert.Equal(0x00000200u, (uint)(bus.ReadWordBigEndian(4, M68kFunctionCode.SupervisorData) << 16 | bus.ReadWordBigEndian(6, M68kFunctionCode.SupervisorData)));
        byte[] title = new byte[15];
        for (int i = 0; i < title.Length; i++) title[i] = bus.ReadByte(0x100u + (uint)i, M68kFunctionCode.UserData);
        Assert.Equal("SEGA MEGA DRIVE", System.Text.Encoding.ASCII.GetString(title));
        Cpu68000 cpu = new(bus);
        cpu.Step();
        Assert.Equal(0x2A, cpu.GetRegister("D0"));
        Assert.Equal(0x202u, cpu.ProgramCounter);
    }

    [Fact]
    public void CartridgeRomAndWorkRamMirrorAndWordAccessUseBigEndian()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        bus.InsertCartridge(CreateRom());
        Assert.Equal(bus.ReadByte(0x100, M68kFunctionCode.UserProgram), bus.ReadByte(0x8100, M68kFunctionCode.UserProgram));
        bus.WriteWordBigEndian(0xE01234, 0x5AA5, M68kFunctionCode.SupervisorData);
        Assert.Equal((byte)0x5A, bus.ReadByte(0xE01234, M68kFunctionCode.UserData));
        Assert.Equal((byte)0xA5, bus.ReadByte(0xFF1235, M68kFunctionCode.UserData));
        Assert.Equal(0x5AA5, bus.ReadWordBigEndian(0xFF1234, M68kFunctionCode.UserData));
    }

    [Fact]
    public void SramHeaderMapsWritableCartridgeWindow()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        byte[] rom = CreateRom();
        rom[0x1B0] = (byte)'R'; rom[0x1B1] = (byte)'A';
        WriteLong(rom, 0x1B4, 0x00200000); WriteLong(rom, 0x1B8, 0x0020001F);
        bus.InsertCartridge(rom);
        bus.WriteWordBigEndian(0x00200000, 0x1234, M68kFunctionCode.UserData);
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0x00200000, M68kFunctionCode.UserData));
        Assert.Equal(0x00, bus.ReadByte(0x00200020, M68kFunctionCode.UserData));
    }

    // SSF2 mapper (Sega Retro "Super Street Fighter II"; Plutiedev "SSF mapper"): window 0 ($000000-$07FFFF) is ROM
    // page 0; $A130F3..$A130FF (odd bytes) pick the 512 KiB page shown in windows 1..7. Power-on pages are 0..7.
    private static byte[] CreateMappedRom(int pages)
    {
        byte[] rom = new byte[pages * 0x80000];
        WriteLong(rom, 0, 0x00FF0000); WriteLong(rom, 4, 0x00000200);
        for (int page = 0; page < pages; page++) rom[page * 0x80000 + 0x100] = (byte)(0x10 + page);
        return rom;
    }

    [Fact]
    public void RomLargerThanFourMibIsBankedBySsf2Registers()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        bus.InsertCartridge(CreateMappedRom(10)); // 5 MiB, like Super Street Fighter II
        byte Read(uint address) => bus.ReadByte(address, M68kFunctionCode.UserData);
        for (uint window = 0; window < 8; window++) Assert.Equal((byte)(0x10 + window), Read(window * 0x80000 + 0x100));

        bus.WriteByte(0xA130F9, 8, M68kFunctionCode.UserData); // window 4 ($200000) -> page 8
        bus.WriteByte(0xA130F3, 9, M68kFunctionCode.UserData); // window 1 ($080000) -> page 9
        Assert.Equal(0x18, Read(0x200100));
        Assert.Equal(0x19, Read(0x080100));
        Assert.Equal(0x10, Read(0x000100)); // window 0 is fixed
        bus.WriteByte(0xA130FF, 12, M68kFunctionCode.UserData); // page past the end of the image
        Assert.Equal(0xFF, Read(0x380100));

        MegaDriveBusSnapshot snapshot = bus.Capture();
        bus.Reset(); // power-on pages again
        Assert.Equal(0x14, Read(0x200100));
        bus.Restore(snapshot);
        Assert.Equal(0x18, Read(0x200100));
        Assert.Equal(0xFF, Read(0x380100));
        bus.Restore(snapshot with { PageRegisters = null }); // a snapshot from before the mapper existed
        Assert.Equal(0x14, Read(0x200100));
    }

    [Fact]
    public void RomOfFourMibOrLessIgnoresMapperRegisters()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        bus.InsertCartridge(CreateMappedRom(8)); // exactly 4 MiB
        bus.WriteByte(0xA130F9, 0, M68kFunctionCode.UserData);
        Assert.Equal(0x14, bus.ReadByte(0x200100, M68kFunctionCode.UserData));
    }

    [Fact]
    public void Z80BankWindowSeesTheMappedPages()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        bus.InsertCartridge(CreateMappedRom(10));
        bus.WriteByte(0xA130F9, 8, M68kFunctionCode.UserData);
        for (int bit = 0; bit < 9; bit++) bus.WriteZ80Memory(0x6000, (byte)(((0x200000 >> 15) >> bit) & 1)); // bank = $200000
        Assert.Equal(0x18, bus.ReadZ80Memory(0x8000 + 0x100));
    }

    [Fact]
    public void SramReportsChangesAndLoadsOnlyAMatchingSize()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        byte[] rom = CreateRom();
        rom[0x1B0] = (byte)'R'; rom[0x1B1] = (byte)'A';
        WriteLong(rom, 0x1B4, 0x00200000); WriteLong(rom, 0x1B8, 0x0020001F);
        Assert.Equal(0x20, MegaDriveBus.SramLength(rom));
        Assert.Equal(0, MegaDriveBus.SramLength(CreateRom()));
        bus.InsertCartridge(rom);
        Assert.True(bus.HasSram);
        Assert.False(bus.SramDirty);
        bus.WriteByte(0x00200003, 0x5A, M68kFunctionCode.UserData);
        Assert.True(bus.SramDirty);
        Assert.Equal(0x5A, bus.ReadSram()[3]);
        bus.MarkSramClean();
        Assert.False(bus.LoadSram(new byte[0x10])); // wrong size: ignored
        Assert.Equal(0x5A, bus.ReadByte(0x00200003, M68kFunctionCode.UserData));
        byte[] saved = new byte[0x20]; saved[7] = 0x77;
        Assert.True(bus.LoadSram(saved));
        Assert.False(bus.SramDirty);
        Assert.Equal(0x77, bus.ReadByte(0x00200007, M68kFunctionCode.UserData));
        Assert.Equal(0x00, bus.ReadByte(0x00200003, M68kFunctionCode.UserData));
        bus.WriteByte(0x00100000, 1, M68kFunctionCode.UserData); // a write outside the SRAM window changes nothing
        Assert.False(bus.SramDirty);
    }

    [Fact]
    public void Z80BusRequestAndResetAreSeparateControls()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        bus.WriteWordBigEndian(MegaDriveBus.BusRequestAddress, 0x0100, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(MegaDriveBus.ResetAddress, 0x0100, M68kFunctionCode.SupervisorData);
        bus.AdvanceZ80BusState();
        Assert.True(bus.Z80BusGranted);
        Assert.True(bus.Z80ResetReleased);
        bus.WriteWordBigEndian(MegaDriveBus.BusRequestAddress, 0, M68kFunctionCode.SupervisorData);
        Assert.False(bus.Z80BusGranted);
        Assert.True(bus.Z80ResetReleased);
    }

    [Fact]
    public void Z80WindowRequiresGrantedBusAndReleasedResetAndBankShiftSelects32KiB()
    {
        MegaDriveBus bus = CreateBus(out _, out _);
        byte[] rom = new byte[0x10000];
        rom[0x8000] = 0x31;
        rom[0x8001] = 0x72;
        bus.InsertCartridge(rom);
        bus.Z80MemoryRead = _ => 0x5A;

        Assert.Equal(0xFF, bus.ReadByte(MegaDriveBus.Z80Start, M68kFunctionCode.UserData));
        bus.WriteWordBigEndian(MegaDriveBus.BusRequestAddress, 0x0100, M68kFunctionCode.SupervisorData);
        bus.AdvanceZ80BusState();
        Assert.Equal(0xFF, bus.ReadByte(MegaDriveBus.Z80Start, M68kFunctionCode.UserData));
        bus.WriteWordBigEndian(MegaDriveBus.ResetAddress, 0x0100, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x5A, bus.ReadByte(MegaDriveBus.Z80Start, M68kFunctionCode.UserData));

        bus.WriteZ80Memory(0x6000, 1);
        for (int i = 0; i < 8; i++) bus.WriteZ80Memory(0x6000, 0);
        Assert.Equal((byte)0x31, bus.ReadZ80Memory(0x8000));
        Assert.Equal((byte)0x72, bus.ReadZ80Memory(0x8001));
        Assert.Equal(0x8000u, bus.Z80BankAddress);
    }

    private static MegaDriveBus CreateBus(out MegaDriveVdp vdp, out Sn76489Psg psg)
    {
        vdp = new MegaDriveVdp(); psg = new Sn76489Psg();
        return new MegaDriveBus(vdp, psg, MegaDriveProfile.All[0]);
    }

    private static byte[] CreateRom()
    {
        byte[] rom = new byte[0x8000];
        WriteLong(rom, 0, 0x00FF0000); WriteLong(rom, 4, 0x00000200);
        System.Text.Encoding.ASCII.GetBytes("SEGA MEGA DRIVE").CopyTo(rom, 0x100);
        rom[0x200] = 0x70; rom[0x201] = 0x2A; // MOVEQ #$2A,D0
        rom[0x202] = 0x60; rom[0x203] = 0xFE; // BRA *
        return rom;
    }

    private static void WriteLong(byte[] bytes, int offset, uint value)
    { bytes[offset] = (byte)(value >> 24); bytes[offset + 1] = (byte)(value >> 16); bytes[offset + 2] = (byte)(value >> 8); bytes[offset + 3] = (byte)value; }
}
