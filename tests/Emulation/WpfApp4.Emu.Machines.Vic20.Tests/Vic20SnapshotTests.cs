using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

public sealed class Vic20SnapshotTests
{
    [Fact]
    public void Vic20_RoundTripsTheSameMachineCycles()
    {
        var kernal = Enumerable.Repeat((byte)0xEA, 0x2000).ToArray();
        new byte[] { 0x31, 0x33, 0x35, 0x37, 0x39, 0x2B, 0x5C, 0x14 }.CopyTo(kernal, 0);
        kernal[64] = 0xFF;
        kernal[0x1FFC] = 0x00; kernal[0x1FFD] = 0xE0;
        var built = Vic20Machine.Create(new Vic20RomSet(new byte[0x2000], kernal, new byte[0x1000]));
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
