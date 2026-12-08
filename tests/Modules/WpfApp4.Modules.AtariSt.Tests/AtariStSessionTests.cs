using System.IO;
using System.ComponentModel;
using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.AtariSt;
using WpfApp4.Modules.AtariSt.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.AtariSt.Tests;

public sealed class AtariStSessionTests
{
    [Fact]
    public void SessionRunsRendersProfileSwitchesAndSerializesState()
    {
        using AtariStEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.Equal("Motorola 68000", session.CpuArchitecture);
        Assert.Equal(3, session.Profiles.Count);
        Assert.False(session.HasRom);
        Assert.False(session.StepFrame());
        Assert.InRange(session.TotalCycles, 160_400, 160_500);
        uint[] pixels = new uint[640 * 400]; long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        byte[] save = session.SaveState();
        long cyclesAtSave = session.TotalCycles;
        session.StepFrame(); session.LoadState(save);
        Assert.Equal(cyclesAtSave, session.TotalCycles);
        Assert.True(session.SelectProfile("st-1040-mono"));
        Assert.Equal(71, session.FramesPerSecond);
        Assert.Equal("st-1040-mono", session.SelectedProfileId);
        Assert.True(session.TypeText("Atari 1\n"));
    }

    [Fact]
    public void WritableDiskIsExclusiveAndEjectKeepsHostFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"atarist-{Guid.NewGuid():N}.st");
        File.WriteAllBytes(path, new byte[80 * 2 * 9 * 512]);
        try
        {
            using AtariStEmulatorSession first = new(new StubLocalization(), _ => null);
            using AtariStEmulatorSession second = new(new StubLocalization(), _ => null);
            Assert.True(first.InsertDisk(path));
            Assert.Contains(first.MediaInUse, media => media.Slot == "disk-0" && media.Writable);
            Assert.True(first.SelectProfile("st-1040-pal"));
            Assert.Equal(Path.GetFullPath(path), first.MountedDiskPath);
            Assert.False(second.InsertDisk(path));
            Assert.NotNull(second.LastError);
            Assert.True(first.EjectDisk());
            Assert.Null(first.MountedDiskPath);
            Assert.Equal(80 * 2 * 9 * 512, new FileInfo(path).Length);
            Assert.True(second.InsertDisk(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ViewModelMediaErrorUsesAttemptedPathWhenDiskIsInUse()
    {
        string pathA = Path.Combine(Path.GetTempPath(), $"atarist-a-{Guid.NewGuid():N}.st");
        string pathB = Path.Combine(Path.GetTempPath(), $"atarist-b-{Guid.NewGuid():N}.st");
        File.WriteAllBytes(pathA, new byte[80 * 2 * 9 * 512]);
        File.WriteAllBytes(pathB, new byte[80 * 2 * 9 * 512]);
        try
        {
            using AtariStEmulatorSession first = new(new StubLocalization(), _ => null);
            using AtariStEmulatorSession second = new(new StubLocalization(), _ => null);
            using AtariStViewModel vm = new(second, new StubUserSettingsService(), new StubLocalization());
            Assert.True(first.InsertDisk(pathA));

            // Attempt with no disk mounted in second: must describe pathA, not null/raw key.
            Assert.False(vm.InsertDisk(pathA));
            Assert.Equal($"{MediaInUseException.MessageKey}:{Path.GetFileName(pathA)}", vm.MediaError);

            // Mount pathB in second, then attempt pathA: must describe pathA, not previous pathB.
            Assert.True(vm.InsertDisk(pathB));
            Assert.False(vm.InsertDisk(pathA));
            Assert.Equal($"{MediaInUseException.MessageKey}:{Path.GetFileName(pathA)}", vm.MediaError);
        }
        finally
        {
            File.Delete(pathA);
            File.Delete(pathB);
        }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
