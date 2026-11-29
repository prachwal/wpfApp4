using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

public sealed class Plus4SnapshotTests
{
    [Fact]
    public void Plus4_RoundTripsTheSameMachineCycles()
    {
        var kernal = Enumerable.Repeat((byte)0xEA, 0x4000).ToArray();
        new byte[] { 0x14, 0x0D, 0x5C, 0x8C, 0x85, 0x89, 0x86, 0x40 }.CopyTo(kernal, 0);
        kernal[64] = 0xFF;
        kernal[0x3FFC] = 0x00; kernal[0x3FFD] = 0xC0;
        var built = Plus4Machine.Create(new Plus4RomSet(new byte[0x4000], kernal));
        RoundTrip(built.Machine);
    }

    private static void RoundTrip(Machine machine)
    {
        var snapshot = Assert.IsAssignableFrom<IMachineSnapshot>(machine.Cpu);
        machine.Run(12_345, CancellationToken.None);
        var saved = snapshot.CaptureSections();
        machine.Run(20_000, CancellationToken.None);
        var expected = snapshot.CaptureSections();
        snapshot.RestoreSections(saved);
        machine.Run(20_000, CancellationToken.None);
        var actual = snapshot.CaptureSections();
        Assert.Equal(expected.Keys.Order().ToArray(), actual.Keys.Order().ToArray());
        foreach (var key in expected.Keys) Assert.Equal(expected[key], actual[key]);
    }
}
