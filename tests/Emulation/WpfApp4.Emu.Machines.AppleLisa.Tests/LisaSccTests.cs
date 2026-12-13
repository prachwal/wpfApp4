using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaSccTests
{
    [Fact]
    public void MappedControlAndDataPortsReachTheCorrectSccChannels()
    {
        AppleLisaBus bus = CreateBus();

        bus.WriteByte(0xD241, 3, M68kFunctionCode.SupervisorData); // Channel B: select WR3.
        bus.WriteByte(0xD241, 1, M68kFunctionCode.SupervisorData); // Enable receiver.
        bus.Scc.Receive(1, 0x5A);

        Assert.Equal(0x5A, bus.ReadByte(0xD245, M68kFunctionCode.SupervisorData));

        bus.WriteByte(0xD243, 3, M68kFunctionCode.SupervisorData); // Channel A: select WR3.
        bus.WriteByte(0xD243, 1, M68kFunctionCode.SupervisorData);
        bus.Scc.Receive(0, 0xA5);

        Assert.Equal(0xA5, bus.ReadByte(0xD247, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void SccInterruptUsesLisaLevelSixAutovector()
    {
        byte[] rom = new byte[0x4000];
        rom[0x10] = 0x4E; rom[0x11] = 0x71; // NOP before the clock propagates SCC IRQ.
        rom[0x78] = 0; rom[0x79] = 0; rom[0x7A] = 0; rom[0x7B] = 0x20; // Autovector 24 + level 6.
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        machine.Bus.Mmu.SetSegment(0, 0, 0, 0x0900);
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        cpu.SetRegister("SP", 0x1FFFE);
        cpu.SetRegister("SR", 0x2000);
        cpu.SetRegister("PC", 0x10);
        machine.Bus.WriteByte(0xD241, 3, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xD241, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xD241, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xD241, 0x10, M68kFunctionCode.SupervisorData); // Receive interrupt.
        machine.Bus.WriteByte(0xD241, 9, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xD241, 8, M68kFunctionCode.SupervisorData); // Master interrupt enable.
        machine.Bus.Scc.Receive(1, 0x37);

        _ = machine.Machine.RunInstruction();
        _ = machine.Machine.RunInstruction();

        Assert.Equal(0x20u, cpu.ProgramCounter);
    }

    [Fact]
    public void SccStateIsIncludedInMachineSnapshotAndResetClearsIt()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        machine.Bus.Mmu.SetSegment(0, 0, 0, 0x0900);
        machine.Bus.WriteByte(0xD241, 3, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xD241, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.Scc.Receive(1, 0x69);
        AppleLisaMachineSnapshot saved = machine.Capture();

        Assert.Equal(0x69, machine.Bus.ReadByte(0xD245, M68kFunctionCode.SupervisorData));
        machine.Restore(saved);
        Assert.Equal(0x69, machine.Bus.ReadByte(0xD245, M68kFunctionCode.SupervisorData));

        JsonObject legacyJson = JsonNode.Parse(JsonSerializer.Serialize(saved))!.AsObject();
        legacyJson[nameof(AppleLisaMachineSnapshot.Bus)]!.AsObject().Remove(nameof(AppleLisaBusSnapshot.Scc));
        AppleLisaMachineSnapshot legacyState = legacyJson.Deserialize<AppleLisaMachineSnapshot>()!;
        machine.Restore(legacyState);
        Assert.False(machine.Bus.Scc.Irq);
        Assert.Equal(0, machine.Bus.Scc.ReadData(1));

        machine.Reset();
        Assert.False(machine.Bus.Scc.Irq);
        Assert.Equal(0, machine.Bus.Scc.ReadData(1));
    }

    private static AppleLisaBus CreateBus()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        bus.Mmu.SetSegment(0, 0, 0, 0x0900); // I/O space: the SCC sits at physical $D241.
        return bus;
    }
}
