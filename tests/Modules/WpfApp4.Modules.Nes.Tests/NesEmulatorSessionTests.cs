using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Modules.Nes.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Nes.Tests;

public sealed class NesEmulatorSessionTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wpfapp4-nes-");
    private readonly NesEmulatorSession _session = new(new TestLocalization());

    [Fact]
    public void InsertCartridgeClaimsReadOnlyMediaAndRendersAFrame()
    {
        string path = WriteRom("loop.nes", [0x4C, 0x00, 0x80]);
        using var second = new NesEmulatorSession(new TestLocalization());

        Assert.True(_session.InsertCartridge(path));
        Assert.True(second.InsertCartridge(path));
        Assert.Equal(new MediaUse("cartridge", path, false), Assert.Single(_session.MediaInUse));
        Assert.False(_session.StepFrame());
        Assert.Equal(1, _session.ReadPpuState().FrameCount);
        Assert.InRange(_session.TotalCycles, 29_770, 29_785);
        long version = -1;
        var frame = new uint[256 * 240];
        Assert.True(_session.TryRender(ref version, frame));
        Assert.False(_session.TryRender(ref version, frame));
        Assert.True(_session.EjectCartridge());
        Assert.Empty(_session.MediaInUse);
    }

    [Fact]
    public void InvalidMapperLeavesThePreviousCartridgeRunning()
    {
        string good = WriteRom("good.nes", [0xEA, 0xEA]);
        string bad = WriteRom("bad.nes", [0xEA], mapper: 8);
        Assert.True(_session.InsertCartridge(good));
        _session.StepInstruction();

        Assert.False(_session.InsertCartridge(bad));

        Assert.Equal(good, _session.CartridgePath);
        Assert.Contains("mapper 8", _session.LastError, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0x8001U, ProgramCounter());
    }

    [Fact]
    public void SelectProfilePalUpdatesRefreshRateAndKeepsCartridge()
    {
        string path = WriteRom("loop.nes", [0x4C, 0x00, 0x80]);
        Assert.True(_session.InsertCartridge(path));

        Assert.True(_session.SelectProfile("NES-PAL"));

        Assert.Equal("nes-pal", _session.SelectedProfileId);
        Assert.Equal(50, _session.FramesPerSecond);
        Assert.Equal(path, _session.CartridgePath);
        Assert.Equal(0x8000U, ProgramCounter());
    }

    [Fact]
    public void SaveStateRestoresCpuAndRefusesAnImageWithTheSameMapper()
    {
        string original = WriteRom("original.nes", [0xEA, 0xEA]);
        string different = WriteRom("different.nes", [0xEA, 0xE8]);
        Assert.True(_session.InsertCartridge(original));
        _session.StepInstruction();
        byte[] snapshot = _session.SaveState();
        _session.StepInstruction();

        _session.LoadState(snapshot);

        Assert.Equal(0x8001U, ProgramCounter());
        Assert.Equal(2, _session.TotalCycles);
        Assert.Throws<InvalidDataException>(() => _session.LoadState([1, 2, 3]));
        byte[] corrupt = [.. snapshot];
        corrupt[^8] ^= 1;
        Assert.Throws<InvalidDataException>(() => _session.LoadState(corrupt));
        Assert.Equal(0x8001U, ProgramCounter());
        Assert.True(_session.InsertCartridge(different));
        Assert.Throws<InvalidDataException>(() => _session.LoadState(snapshot));
        Assert.Equal(different, _session.CartridgePath);
        Assert.Equal(0x8000U, ProgramCounter());
    }

    [Fact]
    public void NamedButtonsAreHeldUntilClearedAndAnUnknownNameDoesNotChangeThem()
    {
        // Strobe the pad, read A and B through $4016, then store each bit in CPU RAM.
        string path = WriteRom("pad.nes",
            [0xA9, 0x01, 0x8D, 0x16, 0x40, 0xA9, 0x00, 0x8D, 0x16, 0x40, 0xAD, 0x16, 0x40, 0x29, 0x01, 0x85, 0x00,
                0xAD, 0x16, 0x40, 0x29, 0x01, 0x85, 0x01, 0x4C, 0x00, 0x80]);
        Assert.True(_session.InsertCartridge(path));
        Assert.True(_session.SetButtons(1, ["a", "B"]));
        Assert.False(_session.SetButtons(1, ["Start", "invalid"]));
        Assert.False(_session.SetButtons(0, []));

        _session.StepFrame();
        Assert.Equal<byte>([1, 1], _session.ReadMemory(0, 2));
        _session.StepFrame();
        Assert.Equal<byte>([1, 1], _session.ReadMemory(0, 2));

        Assert.True(_session.SetButtons(1, []));
        _session.StepFrame();
        Assert.Equal<byte>([0, 0], _session.ReadMemory(0, 2));
    }

    [Fact]
    public void DebugReadsDoNotAdvanceThePpuOrTheMachineClock()
    {
        string path = WriteRom("loop.nes", [0x4C, 0x00, 0x80]);
        Assert.True(_session.InsertCartridge(path));
        _session.StepFrame();
        EmulatorNesPpuState before = _session.ReadPpuState();
        long cycles = _session.TotalCycles;

        _ = _session.ReadMemory(0x2002, 6);
        _ = _session.DisassembleAt(0x2007, 1);

        Assert.Equal(before, _session.ReadPpuState());
        Assert.Equal(cycles, _session.TotalCycles);
    }

    [Fact]
    public void BatteryRamIsExclusiveAndAnExternalEditCreatesAConflictCopy()
    {
        string path = WriteRom("battery.nes", [0xA9, 0x5A, 0x8D, 0x00, 0x60], battery: true);
        string save = Path.ChangeExtension(path, ".sav");
        File.WriteAllBytes(save, new byte[8192]);
        Assert.True(_session.InsertCartridge(path));
        Assert.Contains(new MediaUse("sram", save, true), _session.MediaInUse);
        using var second = new NesEmulatorSession(new TestLocalization());
        Assert.False(second.InsertCartridge(path));

        _session.StepInstruction();
        _session.StepInstruction();
        byte[] external = new byte[8192];
        external[0] = 0xAB;
        File.WriteAllBytes(save, external);
        Assert.True(_session.FlushBattery());

        string conflict = Assert.IsType<string>(_session.BatteryConflictPath);
        Assert.Contains(".conflict-", conflict, StringComparison.Ordinal);
        Assert.Equal(0xAB, File.ReadAllBytes(save)[0]);
        Assert.Equal(0x5A, File.ReadAllBytes(conflict)[0]);
        Assert.Contains(new MediaUse("sram", conflict, true), _session.MediaInUse);
    }

    public void Dispose()
    {
        _session.Dispose();
        _folder.Delete(recursive: true);
    }

    private uint ProgramCounter() => _session.ReadRegisters().Single(register => register.Name == "PC").Value;

    private string WriteRom(string name, byte[] program, int mapper = 0, bool battery = false)
    {
        const int prgSize = 16 * 1024;
        var image = new byte[16 + prgSize];
        "NES\u001A"u8.CopyTo(image);
        image[4] = 1;
        image[6] = (byte)((mapper << 4) | (battery ? 2 : 0));
        program.CopyTo(image, 16);
        image[^3] = 0x80; // reset vector $8000
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, image);
        return path;
    }

    private sealed class TestLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key + " " + string.Join(" ", args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
