using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386DescriptorTests
{
    [Fact]
    public void SgdtAndLgdt_ShouldRoundTrip48BitPseudoDescriptorInRealMode()
    {
        var (cpu, bus) = Create([0x0F, 0x01, 0x06, 0x00, 0x02, 0x0F, 0x01, 0x16, 0x00, 0x02]);
        cpu.State.GdtrLimit = 0x1234; cpu.State.GdtrBase = 0x89ABCDEF;

        cpu.Step();

        bus.Read(0x200).Should().Be(0x34); bus.Read(0x201).Should().Be(0x12);
        bus.Read(0x202).Should().Be(0xEF); bus.Read(0x203).Should().Be(0xCD);
        bus.Read(0x204).Should().Be(0xAB); bus.Read(0x205).Should().Be(0x89);
        cpu.State.GdtrBase = 0;
        cpu.Step();
        cpu.State.GdtrLimit.Should().Be(0x1234);
        cpu.State.GdtrBase.Should().Be(0x00ABCDEF);
    }

    [Fact]
    public void Lgdt32_ShouldLoadAllBaseBitsAndRejectRegisterOperand()
    {
        var (cpu, bus) = Create([0x66, 0x0F, 0x01, 0x16, 0x00, 0x02]);
        bus.Write(0x200, 0x78); bus.Write(0x201, 0x56); bus.Write(0x202, 0x34);
        bus.Write(0x203, 0x12); bus.Write(0x204, 0xBC); bus.Write(0x205, 0x9A);
        cpu.Step();
        cpu.State.GdtrLimit.Should().Be(0x5678);
        cpu.State.GdtrBase.Should().Be(0x9ABC1234);

        var (invalid, invalidBus) = Create([0x0F, 0x01, 0xD0]); // LGDT AX
        invalid.State.CR0 = 1;
        ConfigureFaultGate(invalid, invalidBus, 6);
        invalid.Step();
        invalid.State.EIP.Should().Be(0x200);
    }

    [Fact]
    public void LldtAndLtr_ShouldLoadTablesAndMarkTssBusy()
    {
        var (cpu, bus) = Create([0x0F, 0x00, 0xD0, 0x0F, 0x00, 0xD8]);
        cpu.State.CR0 = 1; cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x17;
        Descriptor(bus, 0x1008, 0x3000, 0x000F, 0x82, 0);
        Descriptor(bus, 0x1010, 0x4000, 0x0067, 0x89, 0);
        cpu.State.AX = 8;

        cpu.Step();
        cpu.State.LdtrSelector.Should().Be(8);
        cpu.State.LdtrCache.Base.Should().Be(0x3000);
        cpu.State.AX = 0x10;
        cpu.Step();
        cpu.State.TrSelector.Should().Be(0x10);
        cpu.State.TrCache.Base.Should().Be(0x4000);
        cpu.State.TrCache.Limit.Should().Be(0x67);
        bus.Read(0x1015).Should().Be(0x8B);
    }

    [Fact]
    public void InvalidLldtSelector_ShouldRaiseGpWithSelectorErrorCode()
    {
        var (cpu, bus) = Create([0x0F, 0x00, 0xD0]);
        cpu.State.CR0 = 1; cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x0F;
        cpu.State.AX = 0x10;
        ConfigureFaultGate(cpu, bus, 13);

        cpu.Step();

        cpu.State.EIP.Should().Be(0x200);
        bus.Read(0x7FF0).Should().Be(0x10);
    }

    [Fact]
    public void LarLslAndVerr_ShouldReadGdtAndLdtDescriptorsWithGranularLimits()
    {
        var (cpu, bus) = Create([
            0x0F, 0x00, 0xD0,                         // lldt ax
            0x66, 0x0F, 0x02, 0xC3,                   // lar eax,ebx
            0x66, 0x0F, 0x03, 0xCB,                   // lsl ecx,ebx
            0x0F, 0x00, 0xE3                        // verr bx
        ]);
        cpu.State.CR0 = 1; cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x0F;
        Descriptor(bus, 0x1008, 0x3000, 0x000F, 0x82, 0);
        Descriptor(bus, 0x3008, 0x1256789A, 0xABCDE, 0x92, 8);
        cpu.State.AX = 8; cpu.State.EBX = 0x000C;

        cpu.Step(); cpu.Step(); cpu.Step(); cpu.Step();

        cpu.GetRegister("EAX").Should().Be(0x809200);
        cpu.GetRegister("ECX").Should().Be(0xABCDEFFF);
        (cpu.GetRegister("EFLAGS") & 0x40).Should().Be(0x40);
    }

    [Fact]
    public void Arpl_ShouldRaiseDestinationRplAndSetOnlyZeroFlagResult()
    {
        var (cpu, _) = Create([0x63, 0xC8]); // arpl ax,cx
        cpu.State.CR0 = 1; cpu.State.AX = 0x100; cpu.State.CX = 0x203;
        cpu.SetRegister("EFLAGS", 0xCD7);

        cpu.Step();

        cpu.State.AX.Should().Be(0x103);
        (cpu.GetRegister("EFLAGS") & 0x40).Should().Be(0x40);
    }

    [Fact]
    public void DescriptorTables_ShouldUseFull32BitBasesAndGranularLimits()
    {
        var (cpu, bus) = Create([
            0x0F, 0x00, 0xD0,                         // lldt ax
            0x66, 0x0F, 0x03, 0xCB                    // lsl ecx,ebx
        ]);
        cpu.State.CR0 = 1; cpu.State.GdtrBase = 0x01001000; cpu.State.GdtrLimit = 0x0F;
        Descriptor(bus, 0x01001008, 0x12345678, 0x000F, 0x82, 0);
        Descriptor(bus, 0x12345680, 0x89ABCDEF, 0xABCDE, 0x92, 8);
        cpu.State.AX = 8; cpu.State.EBX = 0x000C;

        cpu.Step(); cpu.Step();

        cpu.State.LdtrCache.Base.Should().Be(0x12345678);
        cpu.GetRegister("ECX").Should().Be(0xABCDEFFF);
        (cpu.GetRegister("EFLAGS") & 0x40).Should().Be(0x40);
    }

    /// <summary>Regresja: HIMEM.SYS z MS-DOS 6.22 kopiuje rep movsd powyżej 1 MB w "unreal mode" - po powrocie do trybu rzeczywistego limit segmentu zostaje z deskryptora (wcześniej reset do 64 KB dawał #GP w pętli i zawieszał start).</summary>
    [Fact]
    public void RealModeSegmentLoad_ShouldKeepLimitFromLastDescriptor()
    {
        var (cpu, bus) = Create([0x8E, 0xD8, 0x8E, 0xDB]); // mov ds,ax (tryb chroniony), mov ds,bx (po wyjściu z PE)
        cpu.State.CR0 = 1; cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x17;
        Descriptor(bus, 0x1008, 0, 0xFFFFF, 0x92, 0xC);
        cpu.State.AX = 8; cpu.State.BX = 0;
        cpu.Step();
        cpu.State.DsCache.Limit.Should().Be(0xFFFFFFFF);

        cpu.State.CR0 = 0;
        cpu.Step();

        cpu.State.DsCache.Limit.Should().Be(0xFFFFFFFF);
        cpu.State.DsCache.Base.Should().Be(0);
    }

    private static (Cpu80386 Cpu, Ram Bus) Create(byte[] code)
    {
        var bus = new Ram();
        var cpu = new Cpu80386(bus, Moq.Mock.Of<IPortBus>());
        cpu.SetRegister("CS", 0); cpu.SetRegister("DS", 0); cpu.SetRegister("SS", 0);
        cpu.SetRegister("EIP", 0x100); cpu.SetRegister("SP", 0x8000);
        for (var i = 0; i < code.Length; i++) bus.Write(0x100u + (uint)i, code[i]);
        return (cpu, bus);
    }

    private static void Descriptor(Ram bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        bus.Write(address, (byte)limit); bus.Write(address + 1, (byte)(limit >> 8));
        bus.Write(address + 2, (byte)baseAddress); bus.Write(address + 3, (byte)(baseAddress >> 8));
        bus.Write(address + 4, (byte)(baseAddress >> 16)); bus.Write(address + 5, access);
        bus.Write(address + 6, (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4)));
        bus.Write(address + 7, (byte)(baseAddress >> 24));
    }

    private static void ConfigureFaultGate(Cpu80386 cpu, Ram bus, byte vector)
    {
        var cpl = (byte)(cpu.State.CS & 3);
        var selector = (ushort)(0x18 | cpl);
        cpu.State.GdtrLimit = Math.Max(cpu.State.GdtrLimit, (ushort)0x1F);
        Descriptor(bus, cpu.State.GdtrBase + 0x18, 0, 0xFFFFF, (byte)(0x9B | (cpl << 5)), 0xC);
        var gate = cpu.State.IdtrBase = 0x5000;
        cpu.State.IdtrLimit = 0x7FF;
        var address = gate + (uint)vector * 8;
        bus.Write(address, 0); bus.Write(address + 1, 2);
        bus.Write(address + 2, (byte)selector); bus.Write(address + 3, (byte)(selector >> 8));
        bus.Write(address + 4, 0); bus.Write(address + 5, (byte)(0x8E | (cpl << 5)));
        bus.Write(address + 6, 0); bus.Write(address + 7, 0);
    }

    private sealed class Ram : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
    }
}
