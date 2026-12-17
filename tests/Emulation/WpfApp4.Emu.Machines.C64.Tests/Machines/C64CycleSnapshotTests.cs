using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64CycleSnapshotTests
{
    [Fact]
    public void Snapshot_RestoreAndRunSameCycles_RecreatesCpuMemoryAndDeviceState()
    {
        var machine = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms()).Machine;
        var snapshotDevice = Assert.IsAssignableFrom<IMachineSnapshot>(machine.Cpu);
        machine.Run(12_345, CancellationToken.None);
        var serialized = MachineSnapshotFile.Serialize(new MachineSnapshot(snapshotDevice.MachineKey,
            MachineSnapshotFile.CurrentVersion, snapshotDevice.CaptureSections()));

        machine.Run(20_000, CancellationToken.None);
        var expected = snapshotDevice.CaptureSections();

        var parsed = MachineSnapshotFile.Parse(serialized, "c64");
        snapshotDevice.RestoreSections(parsed.Sections);
        machine.Run(20_000, CancellationToken.None);
        var actual = snapshotDevice.CaptureSections();

        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach (var key in expected.Keys) Assert.True(expected[key].AsSpan().SequenceEqual(actual[key]), key);
    }

    [Fact]
    public void Snapshot_WithSecondSidAndReu_RestoreAndRunSameCycles_RecreatesAllState()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), sidModel: SidModel.Mos8580, secondSidAddress: 0xD500);
        var machine = built.Machine;
        var bus = Assert.IsType<C64CycleBus>(machine.Bus);
        var reu = new ReuCartridge(256);
        bus.Insert(reu);
        machine.Cpu.Step(); // process /RESET pulse from inserting cartridge

        for (var i = 0; i < 32; i++) bus.Write((uint)(0x2000 + i), (byte)(0x40 + i));
        bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x20);
        bus.Write(0xDF04, 0x10); bus.Write(0xDF05, 0x02);
        bus.Write(0xDF06, 0x01);
        bus.Write(0xDF07, 32); bus.Write(0xDF08, 0x00);
        bus.Write(0xDF01, 0x90); // stash 32 bytes to REU bank 1 $0210

        bus.Write(0xD500, 0x25);
        bus.Write(0xD501, 0x1C);
        bus.Write(0xD505, 0x14);
        bus.Write(0xD506, 0xF0);
        bus.Write(0xD518, 0x0F);
        bus.Write(0xD504, 0x21);

        var snapshotDevice = Assert.IsAssignableFrom<IMachineSnapshot>(machine.Cpu);
        machine.Run(12_345, CancellationToken.None);
        var captured = snapshotDevice.CaptureSections();
        Assert.True(captured.ContainsKey("sid2"));
        Assert.True(captured.ContainsKey("reu"));
        var serialized = MachineSnapshotFile.Serialize(new MachineSnapshot(snapshotDevice.MachineKey,
            MachineSnapshotFile.CurrentVersion, captured));

        machine.Run(20_000, CancellationToken.None);
        var expected = snapshotDevice.CaptureSections();

        var parsed = MachineSnapshotFile.Parse(serialized, "c64");
        var restored = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), sidModel: SidModel.Mos8580, secondSidAddress: 0xD500);
        var restoredSnapshot = Assert.IsAssignableFrom<IMachineSnapshot>(restored.Machine.Cpu);
        restoredSnapshot.RestoreSections(parsed.Sections);
        restored.Machine.Run(20_000, CancellationToken.None);
        var actual = restoredSnapshot.CaptureSections();

        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach (var key in expected.Keys) Assert.True(expected[key].AsSpan().SequenceEqual(actual[key]), key);
        var restoredReu = Assert.IsType<ReuCartridge>(Assert.IsType<C64CycleBus>(restored.Machine.Bus).Cartridge);
        Assert.Equal((byte)0x40, restoredReu.Memory[(1 << 16) + 0x0210]);
        Assert.Equal((byte)0x21, Assert.IsType<Mos6581Sid>(restored.Devices["sid2"]).RawRegister(0x04));
    }

    [Fact]
    public void Snapshot_WithoutReu_EjectsReuOnRestore()
    {
        var plain = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var plainSnapshot = Assert.IsAssignableFrom<IMachineSnapshot>(plain.Machine.Cpu);
        plain.Machine.Run(1_000, CancellationToken.None);
        var sectionsWithoutReu = plainSnapshot.CaptureSections();
        Assert.False(sectionsWithoutReu.ContainsKey("reu"));

        var withReu = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms());
        var withReuBus = Assert.IsType<C64CycleBus>(withReu.Machine.Bus);
        withReuBus.Insert(new ReuCartridge(128));
        var withReuSnapshot = Assert.IsAssignableFrom<IMachineSnapshot>(withReu.Machine.Cpu);

        withReuSnapshot.RestoreSections(sectionsWithoutReu);

        Assert.Null(withReuBus.Cartridge);
    }
}
