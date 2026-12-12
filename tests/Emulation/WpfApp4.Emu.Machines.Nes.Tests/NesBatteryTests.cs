using WpfApp4.Emu.Machines.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>The battery file beside a ROM: the due-for-save rule, exact-size load and the conflict copy. No timers here.</summary>
public sealed class NesBatteryTests : IDisposable
{
    private const int Size = 8 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nes-battery-" + Guid.NewGuid().ToString("N"));

    public NesBatteryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Save_Written_Beside_Rom_After_Delay()
    {
        var t0 = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(NesBatteryFile.IsDueForSave(dirty: true, t0, t0.AddSeconds(1.9)));
        Assert.True(NesBatteryFile.IsDueForSave(dirty: true, t0, t0.AddSeconds(2)));
        Assert.False(NesBatteryFile.IsDueForSave(dirty: false, t0, t0.AddSeconds(10)));

        var file = new NesBatteryFile(Path.Combine(_dir, "game.nes"));
        Assert.False(file.TryLoad(Size, out _)); // no save yet

        NesBatterySaveResult result = file.Save(Filled(0x42));

        Assert.Equal(Path.Combine(_dir, "game.sav"), result.Path);
        Assert.False(result.IsConflict);
        Assert.Equal(Filled(0x42), File.ReadAllBytes(Path.Combine(_dir, "game.sav")));
    }

    [Fact]
    public void Exact_Size_Save_File_Is_Loaded()
    {
        File.WriteAllBytes(Path.Combine(_dir, "game.sav"), Filled(0x07));
        var file = new NesBatteryFile(Path.Combine(_dir, "game.nes"));

        Assert.True(file.TryLoad(Size, out byte[] data));
        Assert.Equal(Filled(0x07), data);
    }

    [Fact]
    public void Wrong_Size_Save_File_Is_Ignored()
    {
        string save = Path.Combine(_dir, "game.sav");
        File.WriteAllBytes(save, new byte[100]);
        var file = new NesBatteryFile(Path.Combine(_dir, "game.nes"));

        Assert.False(file.TryLoad(Size, out byte[] data));
        Assert.Empty(data);

        // The ignored file is not this cartridge's save, so a later write goes beside it and leaves it as it is.
        NesBatterySaveResult result = file.Save(Filled(0x09));
        Assert.True(result.IsConflict);
        Assert.Equal(new byte[100], File.ReadAllBytes(save));
    }

    [Fact]
    public void Externally_Changed_Save_Goes_To_Conflict_File()
    {
        string save = Path.Combine(_dir, "game.sav");
        File.WriteAllBytes(save, Filled(0x11));
        var file = new NesBatteryFile(Path.Combine(_dir, "game.nes"));
        Assert.True(file.TryLoad(Size, out _));

        File.WriteAllBytes(save, Filled(0x22)); // another program changed the file after the load

        NesBatterySaveResult result = file.Save(Filled(0x33));

        Assert.True(result.IsConflict);
        Assert.Matches(@"^game\.conflict-\d{8}-\d{6}(-\d+)?\.sav$", Path.GetFileName(result.Path));
        Assert.Equal(Filled(0x22), File.ReadAllBytes(save)); // the external change stays byte-identical
        Assert.Equal(Filled(0x33), File.ReadAllBytes(result.Path));
    }

    [Fact]
    public void Save_Created_Externally_After_A_Missing_Load_Goes_To_Conflict_File()
    {
        var file = new NesBatteryFile(Path.Combine(_dir, "game.nes"));
        Assert.False(file.TryLoad(Size, out _));

        File.WriteAllBytes(Path.Combine(_dir, "game.sav"), Filled(0x22));
        NesBatterySaveResult result = file.Save(Filled(0x33));

        Assert.True(result.IsConflict);
        Assert.Equal(Filled(0x22), File.ReadAllBytes(Path.Combine(_dir, "game.sav")));
    }

    [Fact]
    public void Own_Later_Saves_Overwrite_The_Same_File()
    {
        var file = new NesBatteryFile(Path.Combine(_dir, "game.nes"));
        Assert.False(file.TryLoad(Size, out _));

        NesBatterySaveResult first = file.Save(Filled(0x01));
        NesBatterySaveResult second = file.Save(Filled(0x02));

        Assert.False(second.IsConflict);
        Assert.Equal(first.Path, second.Path);
        Assert.Equal(Filled(0x02), File.ReadAllBytes(second.Path));
    }

    private static byte[] Filled(byte value)
    {
        var data = new byte[Size];
        Array.Fill(data, value);
        return data;
    }
}
