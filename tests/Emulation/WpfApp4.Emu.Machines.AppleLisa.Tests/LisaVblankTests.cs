using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaVblankTests
{
    [Fact]
    public void StatusRegisterShowsMaskedVblankForNinetyMicrosecondsIndependentlyOfIrqAcknowledge()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        machine.Bus.Mmu.SetSegment(0, 0, 0x50, 0x7000);
        machine.Bus.Mmu.SetSegment(0, 1, 0x5C, 0x7000);
        machine.Bus.WriteByte(0x401A, 0, M68kFunctionCode.SupervisorData);

        machine.Machine.Idle(AppleLisaProfile.CpuClockHz / 60);

        Assert.Equal(0x04, machine.Bus.ReadByte(0x24000, M68kFunctionCode.SupervisorData)); // Physical $F800.
        Assert.True(machine.Bus.VblankPending);
        AppleLisaMachineSnapshot saved = machine.Capture();
        machine.Machine.Idle(458);
        Assert.Equal(0, machine.Bus.ReadByte(0x24000, M68kFunctionCode.SupervisorData));
        Assert.True(machine.Bus.VblankPending);
        machine.Restore(saved);
        Assert.Equal(0x04, machine.Bus.ReadByte(0x24000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xF1, machine.Bus.AcknowledgeInterrupt(1));
    }

    [Fact]
    public void MaskRegistersDisableAndEnableVblankInterruptWithoutAcknowledge()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        bus.Mmu.SetSegment(0, 0, 0x50, 0x7000);
        bus.Mmu.SetSegment(0, 1, 0x5C, 0x7000);

        bus.WriteByte(0x401A, 0, M68kFunctionCode.SupervisorData); // Physical $E01A: set mask, enable IRQ.
        Assert.True(bus.VblankMasked);

        bus.RaiseVblank();
        Assert.Equal(0x04, bus.ReadByte(0x24000, M68kFunctionCode.SupervisorData)); // Physical $F800.
        bus.WriteByte(0x4018, 0, M68kFunctionCode.SupervisorData); // Physical $E018: reset mask, disable IRQ.

        Assert.False(bus.VblankMasked);
        Assert.Equal(0, bus.ReadByte(0x24000, M68kFunctionCode.SupervisorData));
        Assert.True(bus.VblankPending);
        Assert.Equal(0xF1, bus.AcknowledgeInterrupt(1));
        Assert.False(bus.VblankPending);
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
