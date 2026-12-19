using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486PagingAndAlignmentTests
{
    [Theory]
    [InlineData(0x83, 0x06)] // ADD
    [InlineData(0x83, 0x0E)] // OR
    [InlineData(0x01, 0x06)] // ADD register
    [InlineData(0xF7, 0x1E)] // NEG
    [InlineData(0xFF, 0x06)] // INC
    [InlineData(0xFF, 0x0E)] // DEC
    public void ReadModifyWriteFault_ShouldPreserveFlags(int opcode, int modrm)
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX);
        cpu.State.CR3 = 0x1000;
        cpu.State.CR0 = 0x80010011;
        cpu.State.CS = 8;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, false, false, true);
        cpu.State.DsCache = new(0, 0, 0xFFFFF, 0x93, true, false, true);
        cpu.State.RawEflags = 0x8D7;
        bus.Put(0x1000, 0x2007);
        bus.Put(0x2000, 0x7007);
        bus.Put(0x2008, 0x9005);
        // Redundant prefixes force the slow decoder.
        byte[] instruction = [0x66, 0x66, 0x66, 0x66, 0x66, 0x66, 0x66, 0x66, (byte)opcode, (byte)modrm, 0x00, 0x20];
        bus.Put(0x7100, instruction);
        if (opcode == 0x83) bus.Write(0x710C, 1);
        bus.Put(0x9000, 0);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(14);
        Assert.Equal(0x2000u, cpu.State.CR2);
        Assert.Equal(0x8D5u, cpu.State.RawEflags & 0x8D5);
        Assert.Equal((byte)0, bus.Read(0x9000));
    }

    [Theory]
    [InlineData(3, 7, false, 5)]
    [InlineData(7, 3, false, 5)]
    [InlineData(5, 7, true, 7)]
    [InlineData(7, 5, true, 7)]
    [InlineData(7, 6, false, 4)]
    [InlineData(7, 6, true, 6)]
    public void UserPageAccess_ShouldReportPermissionsFromBothLevels(int directoryFlags, int tableFlags, bool write, int error)
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX);
        EnablePaging(cpu, wp: true);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);
        bus.Put(0x1000, 0x2000u | (uint)directoryFlags);
        bus.Put(0x2004, 0x5000u | (uint)tableFlags);

        var fault = Assert.Throws<Cpu80386FaultException>(() => cpu.TranslateLinearAddress(0x1234, write));

        Assert.Equal(14, fault.Vector);
        Assert.Equal((uint)error, fault.ErrorCode);
        Assert.Equal(0x1234u, cpu.State.CR2);
    }

    [Fact]
    public void Cr0Wp_ShouldProtectSupervisorWriteOnPageWalk()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX);
        EnablePaging(cpu, wp: true);
        MapReadOnlyPage(bus);

        var fault = Assert.Throws<Cpu80386FaultException>(() => cpu.TranslateLinearAddress(0x1234, write: true));

        fault.Vector.Should().Be(14);
        fault.ErrorCode.Should().Be(3);
    }

    [Fact]
    public void Cr0Wp_ShouldProtectSupervisorWriteOnTlbHit()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX);
        EnablePaging(cpu, wp: true);
        MapReadOnlyPage(bus);
        cpu.TranslateLinearAddress(0x1234).Should().Be(0x5234);

        var fault = Assert.Throws<Cpu80386FaultException>(() => cpu.TranslateLinearAddress(0x1234, write: true));

        fault.Vector.Should().Be(14);
        fault.ErrorCode.Should().Be(3);
    }

    [Fact]
    public void Cr0WpClear_ShouldKeep386SupervisorWriteBehavior()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX);
        EnablePaging(cpu, wp: false);
        MapReadOnlyPage(bus);

        cpu.TranslateLinearAddress(0x1234, write: true).Should().Be(0x5234);
    }

    [Fact]
    public void Invlpg_ShouldInvalidateOnlyTheRequestedTlbPage()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX);
        cpu.State.CR0 = 0x80000011;
        cpu.State.CR3 = 0x1000;
        cpu.State.CS = 8;
        cpu.State.DS = 0;
        cpu.State.DsCache = new(0, 0, 0xFFFFF, 0x93, true, true, true);
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, false, true, true);
        bus.Put(0x1000, 0x2007);
        bus.Put(0x2000, 0x7007); // linear page 0: code
        bus.Put(0x2004, 0x5007); // linear page 1: data
        bus.Put(0x2008, 0x8007); // linear page 2: second data page
        bus.Write(0x7100, 0x0F);
        bus.Write(0x7101, 0x01);
        bus.Write(0x7102, 0x38); // INVLPG [BX+SI]
        bus.Write(0x5234, 0x11);
        bus.Write(0x6234, 0x22);
        bus.Write(0x8234, 0x33);
        bus.Write(0x9234, 0x44);
        cpu.LinearBus.Read(0x1234).Should().Be(0x11);
        cpu.LinearBus.Read(0x2234).Should().Be(0x33);
        bus.Put(0x2004, 0x6007);
        bus.Put(0x2008, 0x9007);
        cpu.LinearBus.Read(0x1234).Should().Be(0x11);
        cpu.LinearBus.Read(0x2234).Should().Be(0x33);
        cpu.SetRegister("BX", 0x1000);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.State.EIP.Should().Be(0x103);
        cpu.LinearBus.Read(0x1234).Should().Be(0x22);
        cpu.LinearBus.Read(0x2234).Should().Be(0x33);
    }

    [Fact]
    public void AlignmentCheck_ShouldRaiseAcForUnalignedUserWordAccess()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8B, 0x00]); // MOV AX,[BX+SI]
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: true);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(17);
    }

    [Fact]
    public void AlignmentCheck_ShouldNotRaiseAtCpl0()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void AlignmentCheck_ShouldRaiseForUnalignedUserWordInProtectedMode()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(17);
    }

    [Fact]
    public void AlignmentCheck_ShouldAllowAlignedUserWord()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 2);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void AlignmentCheck_ShouldRaiseForUnalignedUserDword()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x8B, 0x00]); // MOV EAX,[BX+SI]
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(17);
    }

    [Fact]
    public void AlignmentCheck_ShouldRaiseForUnalignedSgdtInRing3()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0x01, 0x00]); // SGDT [BX+SI]
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(17);
    }

    [Fact]
    public void AlignmentCheck_ShouldAllowAlignedUserDword()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 4);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void AlignmentCheck_ShouldAllowByteAccessAtAnyAddress()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8A, 0x00]); // MOV AL,[BX+SI]
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AlignmentCheck_ShouldNotRaiseAtCplOneOrTwo(byte cpl)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: cpl);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AlignmentCheck_ShouldRequireBothAmAndAc(bool disableAm, bool disableAc)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        EnableAlignmentCheck(cpu, virtual8086: false, cpl: 3);
        if (disableAm) cpu.State.CR0 &= ~0x40000u;
        if (disableAc) cpu.State.RawEflags &= ~0x40000u;

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void AlignmentCheck_ShouldNotAffect386EvenIfRawBitsAreSet()
    {
        var (cpu, _) = Create(Cpu80386Model.I80386DX, [0x8B, 0x00]);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 1);
        cpu.State.CR0 |= 0x40000;
        cpu.State.RawEflags |= 0x60000;

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    private static (Cpu80386 Cpu, FlatBus Bus) Create(Cpu80386Model model, byte[]? program = null)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), model);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("ESP", 0x8000);
        if (program is not null) bus.Put(0x100, program);
        return (cpu, bus);
    }

    private static void EnablePaging(Cpu80386 cpu, bool wp)
    {
        cpu.State.CR3 = 0x1000;
        cpu.State.CR0 = 0x80000011u | (wp ? 0x10000u : 0u);
    }

    private static void MapReadOnlyPage(FlatBus bus)
    {
        bus.Put(0x1000, 0x2005); // present, user-accessible PDE
        bus.Put(0x2004, 0x5005); // present, user-accessible, read-only PTE
    }

    private static void EnableAlignmentCheck(Cpu80386 cpu, bool virtual8086, byte cpl = 0)
    {
        cpu.State.CR0 = (cpu.State.CR0 & ~1u) | 0x40001u;
        cpu.State.RawEflags = 2 | 0x40000u | (virtual8086 ? 0x20000u : 0u);
        if (cpl > 0 && !virtual8086)
        {
            var selector = (ushort)(8 | cpl);
            var access = (byte)(0x9B | (cpl << 5));
            cpu.State.CS = selector;
            cpu.State.CsCache = new(selector, 0, 0xFFFFF, access, false, true, true);
        }
        cpu.State.ProtectedModeEntryCplZero = !virtual8086 && cpl == 0;
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
        public void Put(uint address, byte[] bytes) { for (var index = 0; index < bytes.Length; index++) _memory[address + (uint)index] = bytes[index]; }
        public void Put(uint address, uint value) { for (var index = 0; index < 4; index++) _memory[address + (uint)index] = (byte)(value >> (index * 8)); }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
