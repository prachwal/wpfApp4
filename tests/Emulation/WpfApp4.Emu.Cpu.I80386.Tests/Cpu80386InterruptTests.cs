using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386InterruptTests
{
    [Fact]
    public void Iret_ShouldRestoreVirtual8086FrameAndRealModeSegments()
    {
        var (cpu, bus) = Create([0xCF]);
        cpu.State.CS = 8; cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.SS = 0x10; cpu.State.SsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.EFLAGS = 0x3002; cpu.State.ESP = 0x8000;
        uint[] frame = [0x123, 0x456, 0x00023002, 0x7000, 0x789, 0x11, 0x22, 0x33, 0x44];
        for (var i = 0; i < frame.Length; i++)
            for (var b = 0; b < 4; b++) bus.Write(0x8000u + (uint)(i * 4 + b), (byte)(frame[i] >> (b * 8)));

        cpu.Step();

        cpu.State.EIP.Should().Be(0x123);
        cpu.State.CS.Should().Be(0x456);
        cpu.State.SS.Should().Be(0x789);
        cpu.State.ESP.Should().Be(0x7000);
        cpu.State.ES.Should().Be(0x11); cpu.State.DS.Should().Be(0x22);
        cpu.State.FS.Should().Be(0x33); cpu.State.GS.Should().Be(0x44);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
        cpu.State.CsCache.Base.Should().Be(0x4560);
        cpu.State.SsCache.Base.Should().Be(0x7890);
    }

    [Fact]
    public void IntFromVirtual8086_ShouldEnterMonitorAndIretBackToGuest()
    {
        var (cpu, bus) = Create([]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.CS = 0x456; cpu.State.CsCache = new(0x456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x789; cpu.State.SsCache = new(0x789, 0x7890, 0xFFFF, 0x93, false, false, true);
        cpu.State.ES = 0x11; cpu.State.DS = 0x22; cpu.State.FS = 0x33; cpu.State.GS = 0x44;
        cpu.State.EsCache = new(0x11, 0x110, 0xFFFF, 0x93, false, false, true);
        cpu.State.DsCache = new(0x22, 0x220, 0xFFFF, 0x93, false, false, true);
        cpu.State.FsCache = new(0x33, 0x330, 0xFFFF, 0x93, false, false, true);
        cpu.State.GsCache = new(0x44, 0x440, 0xFFFF, 0x93, false, false, true);
        cpu.State.EFLAGS = 0x23002; cpu.State.ESP = 0xBEEF7000;
        bus.Write(0x4660, 0xCD); bus.Write(0x4661, 0x30); bus.Write(0x200, 0xCF);
        cpu.State.TrSelector = 0x28; cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x89, false, false, true);
        bus.Write(0x3004, 0x00); bus.Write(0x3005, 0x90); bus.Write(0x3008, 0x10);
        Gate(bus, 0x5000 + 0x30 * 8, 8, 0x200, 0xEE);

        cpu.Step();

        cpu.State.CS.Should().Be(8); cpu.State.SS.Should().Be(0x10);
        cpu.State.ESP.Should().Be(0x8FDC);
        bus.Read(0x8FDC).Should().Be(0x02); // return EIP
        bus.Read(0x8FE0).Should().Be(0x56); // V86 CS
        bus.Read(0x8FE4).Should().Be(0x02); // EFLAGS low byte
        Read32(bus, 0x8FE8).Should().Be(0xBEEF7000); // full V86 ESP
        bus.Read(0x8FEC).Should().Be(0x89); // V86 SS
        bus.Read(0x8FF0).Should().Be(0x11); // ES
        bus.Read(0x8FF4).Should().Be(0x22); // DS
        bus.Read(0x8FF8).Should().Be(0x33); // FS
        bus.Read(0x8FFC).Should().Be(0x44); // GS

        cpu.Step();

        cpu.State.CS.Should().Be(0x456); cpu.State.SS.Should().Be(0x789);
        cpu.State.ESP.Should().Be(0xBEEF7000); cpu.State.EIP.Should().Be(0x102);
        cpu.State.ES.Should().Be(0x11); cpu.State.DS.Should().Be(0x22);
        cpu.State.FS.Should().Be(0x33); cpu.State.GS.Should().Be(0x44);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
    }

    [Fact]
    public void HltInVirtual8086_ShouldRaiseGeneralProtectionFaultForMonitor()
    {
        var (cpu, bus) = Create([0xF4]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.CS = 0x456; cpu.State.CsCache = new(0x456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x789; cpu.State.SsCache = new(0x789, 0x7890, 0xFFFF, 0x93, false, false, true);
        cpu.State.ESP = 0xBEEF7000; cpu.State.EFLAGS = 0x23002;
        cpu.State.TrSelector = 0x28; cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x89, false, false, true);
        bus.Write(0x3004, 0x00); bus.Write(0x3005, 0x90); bus.Write(0x3008, 0x10);
        bus.Write(0x4660, 0xF4);
        Gate(bus, 0x5000 + 13 * 8, 8, 0x200, 0x8E);

        cpu.Step();

        cpu.State.CS.Should().Be(8);
        cpu.State.EIP.Should().Be(0x200);
        (cpu.State.EFLAGS & 0x20000).Should().Be(0);
        cpu.Halted.Should().BeFalse();
        cpu.Shutdown.Should().BeFalse();
        cpu.LastFaultVector.Should().Be(13);
        Read32(bus, 0x8FD8).Should().Be(0); // #GP error code
        Read32(bus, 0x8FDC).Should().Be(0x100); // restart at HLT for the monitor breakpoint
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IretInVirtual8086WithIopl3_ShouldReturnLocallyAndPreserveVm(bool operandSize32)
    {
        var (cpu, bus) = Create(operandSize32 ? [0x66, 0xCF] : [0xCF]);
        cpu.State.CS = 0x456; cpu.State.CsCache = new(0x456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x789; cpu.State.SsCache = new(0x789, 0x7890, 0xFFFF, 0x93, false, false, true);
        cpu.State.ESP = 0xBEEF7000; cpu.State.EFLAGS = 0x23202;
        bus.Write(0x4660, operandSize32 ? (byte)0x66 : (byte)0xCF);
        if (operandSize32) bus.Write(0x4661, 0xCF);
        var width = operandSize32 ? 32 : 16;
        WriteStackValue(bus, 0x7890 + 0x7000, 0x1234, width);
        WriteStackValue(bus, 0x7890 + 0x7000 + (uint)(width / 8), 0x5678, width);
        WriteStackValue(bus, 0x7890 + 0x7000 + (uint)(2 * width / 8), 0x202, width);

        cpu.Step();

        cpu.State.CS.Should().Be(0x5678, $"EIP={cpu.State.EIP:X8} ESP={cpu.State.ESP:X8} EFLAGS={cpu.State.EFLAGS:X8} shutdown={cpu.Shutdown} fault={cpu.LastFaultVector}:{cpu.LastFaultMessage}");
        cpu.State.CsCache.Base.Should().Be(0x56780);
        cpu.State.EIP.Should().Be(0x1234);
        cpu.State.ESP.Should().Be(0xBEEF7000 + (uint)(3 * width / 8));
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0, $"EFLAGS={cpu.State.EFLAGS:X8} CS={cpu.State.CS:X4} EIP={cpu.State.EIP:X8} ESP={cpu.State.ESP:X8} fault={cpu.LastFaultVector}:{cpu.LastFaultMessage}");
        ((cpu.State.EFLAGS >> 12) & 3).Should().Be(3);
        cpu.Shutdown.Should().BeFalse();
    }

    [Fact]
    public void IretInVirtual8086WithIopl3AndNtSet_ShouldReturnLocallyWithoutTaskSwitch()
    {
        // Arrange
        var (cpu, bus) = Create([0xCF]);
        cpu.State.CS = 0x456;
        cpu.State.CsCache = new(0x456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x789;
        cpu.State.SsCache = new(0x789, 0x7890, 0xFFFF, 0x93, false, false, true);
        cpu.State.ESP = 0x7000;
        cpu.State.EFLAGS = 0x27002; // VM=1, NT=1, IOPL=3
        cpu.State.TrSelector = 0x28;
        cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x8B, false, false, true);
        bus.Write(0x4660, 0xCF);
        WriteStackValue(bus, 0x7890 + 0x7000, 0x1234, 16);
        WriteStackValue(bus, 0x7890 + 0x7002, 0x5678, 16);
        WriteStackValue(bus, 0x7890 + 0x7004, 0x0202, 16);

        // Act
        cpu.Step();

        // Assert
        cpu.State.CS.Should().Be(0x5678);
        cpu.State.EIP.Should().Be(0x1234);
        cpu.State.ESP.Should().Be(0x7006);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
        (cpu.State.EFLAGS & 0x4000).Should().Be(0);
        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void IretInProtectedModeAtRing3WithIopl0_ShouldReturnWithoutFaultAndKeepIfAndIopl()
    {
        // Arrange: PM ring 3, IOPL=0, IF=1 - IRET nie zależy od IOPL (tylko w V86), Windows 3.x KRNL386 tak wraca z obsługi wyjątku
        var (cpu, bus) = Create([0xCF]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.CS = 0x1B; cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, true, true, true);
        cpu.State.SS = 0x23; cpu.State.SsCache = new(0x23, 0, 0xFFFFF, 0xF3, true, true, true);
        cpu.State.EFLAGS = 0x0202; cpu.State.ESP = 0x7000;
        cpu.State.EIP = 0x100;
        WriteStackValue(bus, 0x7000, 0x1234, 32);
        WriteStackValue(bus, 0x7004, 0x1B, 32);
        WriteStackValue(bus, 0x7008, 0x3002, 32); // IOPL=3 w obrazie ze stosu: ring 3 nie może go zmienić

        // Act
        cpu.Step();

        // Assert
        cpu.LastFaultVector.Should().BeNull(cpu.LastFaultMessage);
        cpu.State.CS.Should().Be(0x1B);
        cpu.State.EIP.Should().Be(0x1234);
        ((cpu.State.EFLAGS >> 12) & 3).Should().Be(0);
        (cpu.State.EFLAGS & 0x200).Should().NotBe(0);
    }

    [Fact]
    public void HardwareIrqFromVirtual8086_ShouldEnterProtectedMonitor()
    {
        var (cpu, bus) = Create([]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.CS = 0x456; cpu.State.CsCache = new(0x456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x789; cpu.State.SsCache = new(0x789, 0x7890, 0xFFFF, 0x93, false, false, true);
        cpu.State.EFLAGS = 0x20202; cpu.State.ESP = 0x7000;
        cpu.State.TrSelector = 0x28; cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x89, false, false, true);
        bus.Write(0x3004, 0x00); bus.Write(0x3005, 0x90); bus.Write(0x3008, 0x10);
        Gate(bus, 0x5000 + 0x20 * 8, 8, 0x200, 0x8E);
        cpu.State.PendingMaskableInterrupt = true; cpu.State.MaskableInterruptVector = 0x20;

        cpu.Step();

        cpu.State.CS.Should().Be(8); cpu.State.SS.Should().Be(0x10);
        cpu.State.EIP.Should().Be(0x200); cpu.State.ESP.Should().Be(0x8FDC);
        (cpu.State.EFLAGS & 0x20000).Should().Be(0);
        bus.Read(0x8FE4).Should().Be(0x02); // saved VM EFLAGS
        bus.Read(0x8FEC).Should().Be(0x89); // saved V86 SS
    }

    [Fact]
    public void IntAndIret_ShouldSwitchRingUsingTssAndRestore32BitFrame()
    {
        var (cpu, bus) = Create([0xCD, 0x30]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.CS = 0x1B; cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, true, true, true);
        cpu.State.SS = 0x23; cpu.State.SsCache = new(0x23, 0, uint.MaxValue, 0xF3, true, false, true);
        cpu.State.ESP = 0xA000; cpu.State.EFLAGS = 0xAD7;
        cpu.State.TrSelector = 0x28; cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x89, false, false, true);
        bus.Write(0x3004, 0x00); bus.Write(0x3005, 0x90); bus.Write(0x3006, 0); bus.Write(0x3007, 0);
        bus.Write(0x3008, 0x10); bus.Write(0x3009, 0);
        Gate(bus, 0x5000 + 0x30 * 8, 8, 0x200, 0xEE);
        bus.Write(0x200, 0xCF);

        cpu.Step();

        cpu.State.CS.Should().Be(8);
        cpu.State.SS.Should().Be(0x10);
        cpu.State.ESP.Should().Be(0x8FEC);
        bus.Read(0x8FEC).Should().Be(0x02); // return EIP 0x102
        bus.Read(0x8FF0).Should().Be(0x1B); // old CS
        bus.Read(0x8FF4).Should().Be(0xD7); // old EFLAGS low byte
        bus.Read(0x8FF8).Should().Be(0x00); // old ESP low byte
        bus.Read(0x8FFC).Should().Be(0x23); // old SS

        cpu.Step();

        cpu.State.CS.Should().Be(0x1B);
        cpu.State.SS.Should().Be(0x23);
        cpu.State.ESP.Should().Be(0xA000);
        cpu.State.EIP.Should().Be(0x102);
        (cpu.State.EFLAGS & 0x200).Should().Be(0x200);
    }

    [Fact]
    public void TrapGate_ShouldPreserveIfWhileClearingTf()
    {
        var (cpu, bus) = Create([0xCD, 0x30]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.CS = 8; cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        cpu.State.SS = 0x10; cpu.State.SsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.ESP = 0x8000; cpu.State.EFLAGS = 0x302;
        Gate(bus, 0x5000 + 0x30 * 8, 8, 0x200, 0x8F); // 32-bit trap gate, DPL 0

        cpu.Step();

        (cpu.State.EFLAGS & 0x300).Should().Be(0x200);
        cpu.State.EIP.Should().Be(0x200);
    }

    [Fact]
    public void CallGate_ShouldCopyParametersAndReturnToOuterStackWithRetfImmediate()
    {
        var (cpu, bus) = Create([0x9A, 0, 0, 0, 0, 0x30, 0]);
        ConfigureRingDescriptors(cpu, bus);
        cpu.State.GdtrLimit = 0x37;
        Descriptor(bus, 0x1030, 0, 0, 0xEC, 0); // 32-bit ring-3 call gate
        bus.Write(0x1030, 0x00); bus.Write(0x1031, 0x02); // target offset 0x200
        bus.Write(0x1032, 0x08); bus.Write(0x1033, 0x00); // ring-0 CS
        bus.Write(0x1034, 2); // two dword parameters
        cpu.State.CS = 0x1B; cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, true, true, true);
        cpu.State.SS = 0x23; cpu.State.SsCache = new(0x23, 0, uint.MaxValue, 0xF3, true, false, true);
        cpu.State.ESP = 0xA000;
        cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x89, false, false, true);
        bus.Write(0x3004, 0x00); bus.Write(0x3005, 0x90); bus.Write(0x3008, 0x10);
        bus.Write(0xA000, 0x11); bus.Write(0xA004, 0x22);
        bus.Write(0x200, 0xCA); bus.Write(0x201, 8); bus.Write(0x202, 0);

        cpu.Step();

        cpu.State.CS.Should().Be(8);
        cpu.State.EIP.Should().Be(0x200);
        cpu.State.ESP.Should().Be(0x8FE8);
        bus.Read(0x8FE8).Should().Be(0x07);
        bus.Read(0x8FEC).Should().Be(0x1B);
        bus.Read(0x8FF0).Should().Be(0x11);
        bus.Read(0x8FF4).Should().Be(0x22);
        bus.Read(0x8FF8).Should().Be(0x00);
        bus.Read(0x8FFC).Should().Be(0x23);

        cpu.Step();

        cpu.State.CS.Should().Be(0x1B);
        cpu.State.SS.Should().Be(0x23);
        cpu.State.ESP.Should().Be(0xA008);
        cpu.State.EIP.Should().Be(0x107);
    }

    private static (Cpu80386 Cpu, Ram Bus) Create(byte[] code)
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, Moq.Mock.Of<IPortBus>());
        cpu.State.CR0 = 1; cpu.State.EIP = 0x100; cpu.State.ESP = 0x8000;
        cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x2F;
        cpu.State.IdtrBase = 0x5000; cpu.State.IdtrLimit = 0x7FF;
        for (var i = 0; i < code.Length; i++) bus.Write(0x100u + (uint)i, code[i]);
        return (cpu, bus);
    }

    private static void ConfigureRingDescriptors(Cpu80386 cpu, Ram bus)
    {
        Descriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC); // ring-0 code
        Descriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC); // ring-0 data/stack
        Descriptor(bus, 0x1018, 0, 0xFFFFF, 0xFB, 0xC); // ring-3 code
        Descriptor(bus, 0x1020, 0, 0xFFFFF, 0xF3, 0xC); // ring-3 data/stack
        Descriptor(bus, 0x1028, 0x3000, 0x67, 0x89, 0); // available 386 TSS
    }

    private static void Gate(Ram bus, uint address, ushort selector, uint offset, byte access)
    {
        bus.Write(address, (byte)offset); bus.Write(address + 1, (byte)(offset >> 8));
        bus.Write(address + 2, (byte)selector); bus.Write(address + 3, (byte)(selector >> 8));
        bus.Write(address + 4, 0); bus.Write(address + 5, access);
        bus.Write(address + 6, (byte)(offset >> 16)); bus.Write(address + 7, (byte)(offset >> 24));
    }

    private static uint Read32(IBus bus, uint address) => bus.Read(address)
        | ((uint)bus.Read(address + 1) << 8) | ((uint)bus.Read(address + 2) << 16) | ((uint)bus.Read(address + 3) << 24);

    private static void WriteStackValue(IBus bus, uint address, uint value, int width)
    {
        for (var i = 0; i < width / 8; i++) bus.Write(address + (uint)i, (byte)(value >> (i * 8)));
    }

    private static void Descriptor(Ram bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        bus.Write(address, (byte)limit); bus.Write(address + 1, (byte)(limit >> 8));
        bus.Write(address + 2, (byte)baseAddress); bus.Write(address + 3, (byte)(baseAddress >> 8));
        bus.Write(address + 4, (byte)(baseAddress >> 16)); bus.Write(address + 5, access);
        bus.Write(address + 6, (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4)));
        bus.Write(address + 7, (byte)(baseAddress >> 24));
    }

    private sealed class Ram : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
    }
}
