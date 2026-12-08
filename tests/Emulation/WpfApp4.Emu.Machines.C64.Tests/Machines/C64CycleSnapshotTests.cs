using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Machines.C64;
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
}
