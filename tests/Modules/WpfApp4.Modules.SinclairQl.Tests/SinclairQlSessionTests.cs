using System.IO;
using WpfApp4.Modules.SinclairQl.Services;

namespace WpfApp4.Modules.SinclairQl.Tests;

public sealed class SinclairQlSessionTests
{
    [Fact]
    public void SessionRunsRendersExposesProfilesAndRestoresState()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        Assert.Equal("Motorola 68008-compatible (68000 core)", session.CpuArchitecture);
        Assert.Equal(3, session.Profiles.Count);
        Assert.False(session.HasRom);
        Assert.False(session.StepFrame());
        Assert.InRange(session.TotalCycles, 150_000, 150_010);
        uint[] pixels = new uint[512 * 256];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        Assert.Equal(0xFF000000u, pixels[0]);
        byte[] save = session.SaveState();
        long cyclesAtSave = session.TotalCycles;
        session.StepFrame();
        session.LoadState(save);
        Assert.Equal(cyclesAtSave, session.TotalCycles);
        Assert.True(session.SelectProfile("ql-js-640k"));
        Assert.Equal("ql-js-640k", session.SelectedProfileId);
    }

    [Fact]
    public void WritableMicrodriveImageCannotBeInsertedByTwoSessions()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ql-{Guid.NewGuid():N}.mdv");
        File.WriteAllBytes(path, new byte[WpfApp4.Emu.Machines.SinclairQl.QlMicrodriveImage.StreamLength]);
        try
        {
            using SinclairQlEmulatorSession first = new(_ => null);
            using SinclairQlEmulatorSession second = new(_ => null);
            Assert.True(first.InsertMicrodriveCartridge(0, path));
            Assert.Throws<InvalidDataException>(() => second.LoadState(first.SaveState()));
            Assert.False(second.InsertMicrodriveCartridge(1, path));
            Assert.Contains(first.MediaInUse, media => media.Slot == "mdv1" && media.Writable);
            Assert.True(first.EjectMicrodriveCartridge(0));
        }
        finally { File.Delete(path); }
    }
}
