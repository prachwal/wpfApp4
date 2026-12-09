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

    [Fact]
    public void SavingMicrodriveAfterExternalChangeWritesConflictCopy()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ql-conflict-{Guid.NewGuid():N}.mdv");
        byte[] externalBytes = new byte[WpfApp4.Emu.Machines.SinclairQl.QlMicrodriveImage.StreamLength];
        try
        {
            using SinclairQlEmulatorSession session = new(_ => null);
            File.WriteAllBytes(path, new byte[externalBytes.Length]);
            Assert.True(session.InsertMicrodriveCartridge(0, path));

            Array.Fill(externalBytes, (byte)0xA5);
            File.WriteAllBytes(path, externalBytes);

            Assert.True(session.SaveMicrodriveCartridge(0));
            string conflictPath = Path.Combine(Path.GetDirectoryName(path)!, session.Microdrives[0].CartridgeName!);
            Assert.Contains(".conflict-", conflictPath, StringComparison.Ordinal);
            Assert.Equal(externalBytes, File.ReadAllBytes(path));
            Assert.True(File.Exists(conflictPath));
        }
        finally
        {
            foreach (string candidate in Directory.GetFiles(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}*.mdv"))
                File.Delete(candidate);
        }
    }

    [Fact]
    public void HasRomCachesProbeUntilProfileChangeOrPowerCycle()
    {
        int calls = 0;
        using SinclairQlEmulatorSession session = new(_ => { calls++; return null; });
        Assert.Equal(1, calls);
        Assert.False(session.HasRom);
        Assert.False(session.HasRom);
        Assert.Equal(1, calls);
        Assert.True(session.SelectProfile("ql-mg"));
        Assert.False(session.HasRom);
        Assert.Equal(2, calls);
        session.PowerCycle();
        Assert.Equal(3, calls);
    }

    [Fact]
    public void WriteProtectionIsPreservedAcrossReplaceMachineAndReflectedInMediaInUse()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ql-wp-{Guid.NewGuid():N}.mdv");
        File.WriteAllBytes(path, new byte[WpfApp4.Emu.Machines.SinclairQl.QlMicrodriveImage.StreamLength]);
        try
        {
            using SinclairQlEmulatorSession first = new(_ => null);
            using SinclairQlEmulatorSession second = new(_ => null);
            Assert.True(first.InsertMicrodriveCartridge(0, path));
            Assert.True(first.SetMicrodriveWriteProtection(0, true));
            Assert.True(first.Microdrives[0].IsWriteProtected);
            Assert.Contains(first.MediaInUse, media => media.Slot == "mdv1" && !media.Writable);

            Assert.True(first.SelectProfile("ql-mg"));
            Assert.True(first.Microdrives[0].IsWriteProtected);
            Assert.Contains(first.MediaInUse, media => media.Slot == "mdv1" && !media.Writable);
            Assert.True(first.EjectMicrodriveCartridge(0));

            File.SetAttributes(path, FileAttributes.ReadOnly);
            Assert.True(first.InsertMicrodriveCartridge(0, path));
            Assert.True(first.Microdrives[0].IsWriteProtected);
            Assert.Contains(first.MediaInUse, media => media.Slot == "mdv1" && !media.Writable);
            Assert.True(second.InsertMicrodriveCartridge(0, path));
            File.SetAttributes(path, FileAttributes.Normal);
            Assert.False(first.SetMicrodriveWriteProtection(0, false));
            Assert.Equal(WpfApp4.Services.MediaInUseException.MessageKey, first.MicrodriveError);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
    }
}
