using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class Pc8088RigTests
{
    private const ushort TickCounter = 0x0400;

    // Niezależnie zasemblowany program: inicjalizacja PIC/PIT jak BIOS XT, STI, pętla HLT; ISR INT 8 = INC [0400h], EOI, IRET.
    private static readonly byte[] Main =
    [
        0xFA,                   // 0500 CLI
        0x31, 0xC0,             // 0501 XOR AX,AX
        0x8E, 0xD8,             // 0503 MOV DS,AX
        0x8E, 0xD0,             // 0505 MOV SS,AX
        0xBC, 0x00, 0x7C,       // 0507 MOV SP,7C00h
        0xB0, 0x13, 0xE6, 0x20, // 050A MOV AL,13h / OUT 20h,AL   ICW1
        0xB0, 0x08, 0xE6, 0x21, // 050E MOV AL,08h / OUT 21h,AL   ICW2
        0xB0, 0x09, 0xE6, 0x21, // 0512 MOV AL,09h / OUT 21h,AL   ICW4
        0xB0, 0x00, 0xE6, 0x21, // 0516 MOV AL,00h / OUT 21h,AL   IMR
        0xB0, 0x36, 0xE6, 0x43, // 051A MOV AL,36h / OUT 43h,AL   PIT kanał 0, tryb 3
        0xB0, 0x00, 0xE6, 0x40, // 051E MOV AL,00h / OUT 40h,AL   lo
        0xE6, 0x40,             // 0522 OUT 40h,AL               hi → dzielnik 65536
        0xFB,                   // 0524 STI
        0xF4,                   // 0525 HLT
        0xEB, 0xFD,             // 0526 JMP 0525h
    ];

    private static readonly byte[] Isr =
    [
        0xFF, 0x06, 0x00, 0x04, // 0600 INC WORD [0400h]
        0xB0, 0x20, 0xE6, 0x20, // 0604 MOV AL,20h / OUT 20h,AL   EOI
        0xCF,                   // 0608 IRET
    ];

    [Fact, Trait("Category", "ChipDemos")]
    public void Rig_ShouldDeliverIrq0ToIsrAndCountTicks()
    {
        var rig = new Pc8088Rig();
        var pit = new Pit8253();
        pit.Channel0OutputChanged += high => { if (high) rig.RequestIrq(0); };
        rig.Map(0x40, 4, pit);
        rig.Load(0, 0x0500, Main);
        rig.Load(0, 0x0600, Isr);
        rig.SetVector(0x08, 0, 0x0600);
        rig.Cpu.JumpFar(0, 0x0500);
        var vectors = new List<byte>();
        var eois = 0;
        var irets = 0;
        rig.InterruptAcknowledged += vectors.Add;
        rig.PortWritten += (port, value) => { if (port == 0x20 && value == 0x20) eois++; };
        rig.Iret += () => irets++;

        rig.Run(4_772_727); // 1 s PC/XT

        var ticks = rig.ReadWord(0, TickCounter);
        ticks.Should().BeInRange(18, 19);
        vectors.Should().HaveCount(ticks).And.OnlyContain(static vector => vector == 0x08);
        eois.Should().Be(ticks);
        irets.Should().Be(ticks);
        rig.Pic.VectorBase.Should().Be(0x08);
        rig.Pic.InServiceRegister.Should().Be(0);
        rig.Cpu.Halted.Should().BeTrue();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Rig_WithoutSti_ShouldLeaveIrqInIrr()
    {
        var rig = new Pc8088Rig();
        rig.Load(0, 0x0500, [0xF4, 0xEB, 0xFD]); // HLT / JMP 0500h, IF=0 po resecie
        rig.Cpu.JumpFar(0, 0x0500);
        rig.Out(0x20, 0x13); rig.Out(0x21, 0x08); rig.Out(0x21, 0x09); rig.Out(0x21, 0x00);
        var acknowledged = false;
        rig.InterruptAcknowledged += _ => acknowledged = true;

        rig.RequestIrq(0);
        rig.Run(1000);

        acknowledged.Should().BeFalse();
        rig.Pic.RequestRegister.Should().Be(0x01);
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void CascadeRig_ShouldAcknowledgeSlaveVectorThroughIrq2()
    {
        var rig = new Pc8088Rig(cascade: true);
        rig.Slave.Should().NotBeNull();
        // Inicjalizacja AT (host): master 08h, slave na IRQ2 z wektorami 70h.
        rig.Out(0x20, 0x11); rig.Out(0x21, 0x08); rig.Out(0x21, 0x04); rig.Out(0x21, 0x01); rig.Out(0x21, 0x00);
        rig.Out(0xA0, 0x11); rig.Out(0xA1, 0x70); rig.Out(0xA1, 0x02); rig.Out(0xA1, 0x01); rig.Out(0xA1, 0x00);
        rig.Load(0, 0x0500, [0xFB, 0xF4, 0xEB, 0xFD]); // STI / HLT / JMP 0501h
        rig.Load(0, 0x0600, [0xFF, 0x06, 0x00, 0x04, 0xCF]); // INC WORD [0400h] / IRET (DS=0 po resecie)
        rig.SetVector(0x76, 0, 0x0600);
        rig.Cpu.JumpFar(0, 0x0500);
        var vectors = new List<byte>();
        rig.InterruptAcknowledged += vectors.Add;

        rig.RequestIrq(14);
        rig.Run(1000);

        vectors.Should().Equal(0x76);
        rig.ReadWord(0, TickCounter).Should().Be(1);
        rig.Pic.InServiceRegister.Should().Be(0x04);
        rig.Slave!.InServiceRegister.Should().Be(0x40);
    }
}
