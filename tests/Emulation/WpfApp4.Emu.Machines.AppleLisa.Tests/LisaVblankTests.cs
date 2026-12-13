using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaVblankTests
{
    [Fact]
    public void StatusRegisterShowsVblankForNinetyMicrosecondsIndependentlyOfIrqAcknowledge()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        machine.Bus.Mmu.SetSegment(0, 0, 0x50, 0x0900); // I/O space over physical $0000-$1FFFF: $E01A and $F800 are registers.
        machine.Bus.Mmu.SetSegment(0, 1, 0x5C, 0x0900);
        machine.Bus.WriteByte(0x401A, 0, M68kFunctionCode.SupervisorData);

        machine.Machine.Idle(AppleLisaProfile.CpuClockHz / 60);

        Assert.Equal(0x0B, machine.Bus.ReadByte(0x24001, M68kFunctionCode.SupervisorData)); // Physical $F801: bit 2 low.
        Assert.True(machine.Bus.VblankPending);
        AppleLisaMachineSnapshot saved = machine.Capture();
        machine.Machine.Idle(458);
        Assert.Equal(0x0F, machine.Bus.ReadByte(0x24001, M68kFunctionCode.SupervisorData));
        Assert.True(machine.Bus.VblankPending);
        machine.Restore(saved);
        Assert.Equal(0x0B, machine.Bus.ReadByte(0x24001, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, machine.Bus.AcknowledgeInterrupt(1));
    }

    [Fact]
    public void RetraceEnableAndDisableRegistersWorkWithoutAcknowledge()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        bus.Mmu.SetSegment(0, 0, 0x50, 0x0900);
        bus.Mmu.SetSegment(0, 1, 0x5C, 0x0900);

        bus.WriteByte(0x401A, 0, M68kFunctionCode.SupervisorData); // Physical $E01A: enable the retrace interrupt.
        Assert.True(bus.VblankMasked);

        bus.RaiseVblank();
        Assert.Equal(0x0B, bus.ReadByte(0x24001, M68kFunctionCode.SupervisorData)); // Physical $F801: bit 2 low.
        bus.WriteByte(0x4018, 0, M68kFunctionCode.SupervisorData); // Physical $E018: disable it again.

        Assert.False(bus.VblankMasked);
        Assert.Equal(0x0F, bus.ReadByte(0x24001, M68kFunctionCode.SupervisorData));
        Assert.True(bus.VblankPending);
        Assert.Equal(0xFF, bus.AcknowledgeInterrupt(1));
        Assert.False(bus.VblankPending);
    }

    [Fact]
    public void VblankInterruptUsesLisaLevelOneAutovector()
    {
        byte[] rom = new byte[0x4000];
        rom[0x10] = 0x4E; rom[0x11] = 0x71;
        rom[0x64] = 0; rom[0x65] = 0; rom[0x66] = 0; rom[0x67] = 0x30;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        machine.Bus.Mmu.SetSegment(0, 0, 0, 0x0900);
        machine.Bus.Mmu.SetSegment(0, 1, 0, 0x0900);
        WpfApp4.Emu.Cpu.M68000.Cpu68000 cpu = (WpfApp4.Emu.Cpu.M68000.Cpu68000)machine.Machine.Cpu;
        cpu.SetRegister("SP", 0x1FFFE);
        cpu.SetRegister("SR", 0x2000);
        cpu.SetRegister("PC", 0x10);
        machine.Bus.WriteByte(0xE01A, 0, M68kFunctionCode.SupervisorData);
        machine.Machine.Idle(AppleLisaProfile.CpuClockHz / 60);

        _ = machine.Machine.RunInstruction();

        Assert.Equal(0x30u, cpu.ProgramCounter);
        Assert.False(machine.Bus.VblankPending);
    }

    [Fact]
    public void MissingStatusTimerInLegacySnapshotRestoresAsInactive()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        AppleLisaMachineSnapshot saved = machine.Capture();
        JsonObject json = JsonNode.Parse(JsonSerializer.Serialize(saved))!.AsObject();
        json[nameof(AppleLisaMachineSnapshot.Bus)]!.AsObject().Remove(nameof(AppleLisaBusSnapshot.VblankStatusCycles));

        machine.Restore(json.Deserialize<AppleLisaMachineSnapshot>()!);

        Assert.Equal(0, machine.Bus.VblankStatusCycles);
    }
}
