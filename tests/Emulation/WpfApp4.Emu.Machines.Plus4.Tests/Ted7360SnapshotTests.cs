using System.Text.Json;
using WpfApp4.Emu.Machines.Plus4;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

public sealed class Ted7360SnapshotTests
{
    [Fact]
    public void Snapshot_RestoresRasterTimersAndAudioState()
    {
        var ted = new Ted7360((_, _) => 0xFF, pal: true);
        ted.Write(0x0E, 0x35);
        ted.Write(0x0F, 0x19);
        ted.Write(0x11, 0x3F);
        ted.Advance(12_345);
        var snapshot = ted.CaptureState();
        ted.Advance(20_000);
        var expected = ted.CaptureState();
        ted.RestoreState(snapshot);
        ted.Advance(20_000);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(ted.CaptureState()));
    }
}
