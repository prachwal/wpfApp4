using System.ComponentModel;
using System.Reflection;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Modules.Music;
using WpfApp4.Emu.Music.Sid;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Music.Tests;

public sealed class MusicViewModelTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    private sealed class InMemoryUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = new() { AudioVolumePercent = 75, AudioMuted = false };
        public string SettingsFilePath => "memory";
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
    }

    private sealed class DummyAyMusicFormat : IMusicFormat
    {
        public string Name => "AY Test";
        public MusicChip Chip => MusicChip.Ay;
        public IReadOnlyList<string> Extensions => [".ay"];
        public bool Probe(ReadOnlySpan<byte> data, string fileName) =>
            fileName.EndsWith(".ay", StringComparison.OrdinalIgnoreCase);
        public IMusicPlayer Load(byte[] data, string fileName) => new DummyAyPlayer();

        private sealed class DummyAyPlayer : IMusicPlayer
        {
            public MusicInfo Info { get; } = new("Spectrum Tune", "Tim Follin", "1987", "AY Test", MusicChip.Ay, 2, 1, null);
            public int SampleRate => 44_100;
            public int CurrentSong { get; private set; } = 1;
            public TimeSpan Position => TimeSpan.Zero;
            public bool Ended => false;
            public IReadOnlyList<string> VoiceNames { get; } = ["Channel A", "Channel B", "Channel C"];
            public void SelectSong(int song) => CurrentSong = Math.Clamp(song, 1, 2);
            public void Restart() { }
            public void Render(short[] master, short[][]? voices, int count) => Array.Clear(master, 0, count);
            public IReadOnlyList<(string Name, byte Value)> ReadRegisters() => [("R0", 0x12), ("R7", 0x38)];
            public void Dispose() { }
        }
    }

    /// <summary>Builds a minimal valid PSID v2 file with init/play routines at $1000/$1001 (RTS).</summary>
    private static byte[] BuildMinimalPsid(string title, string author, string released, ushort songs = 2)
    {
        byte[] psid = new byte[0x7C + 4];
        Encoding.ASCII.GetBytes("PSID").CopyTo(psid, 0x00);
        psid[0x04] = 0x00; psid[0x05] = 0x02; // version 2
        psid[0x06] = 0x00; psid[0x07] = 0x7C; // dataOffset 0x7C
        psid[0x08] = 0x10; psid[0x09] = 0x00; // loadAddress $1000
        psid[0x0A] = 0x10; psid[0x0B] = 0x00; // initAddress $1000
        psid[0x0C] = 0x10; psid[0x0D] = 0x01; // playAddress $1001
        psid[0x0E] = (byte)(songs >> 8); psid[0x0F] = (byte)(songs & 0xFF);
        psid[0x10] = 0x00; psid[0x11] = 0x01; // startSong 1
        Encoding.Latin1.GetBytes(title).CopyTo(psid, 0x16);
        Encoding.Latin1.GetBytes(author).CopyTo(psid, 0x36);
        Encoding.Latin1.GetBytes(released).CopyTo(psid, 0x56);
        psid[0x7C] = 0x60; // $1000: RTS (init)
        psid[0x7D] = 0x60; // $1001: RTS (play)
        return psid;
    }

    [Fact]
    public async Task LoadPsidTrack_PopulatesMetadataVoicesRegistersSubtunesAndSettingsSync()
    {
        InMemoryUserSettingsService settings = new();
        MusicFormatRegistry registry = new([new SidFormat()]);
        using MusicViewModel vm = new(registry, settings, new StubLocalizationService());

        Assert.Equal("Audio • 75%", vm.AudioBadgeText);
        Assert.Equal(75, vm.VolumePercent);
        Assert.False(vm.IsMuted);

        byte[] sidData = BuildMinimalPsid("Commando", "Rob Hubbard", "1985 Elite", songs: 3);
        Assert.True(vm.LoadTrackBytes("commando.sid", sidData, autoPlay: false));

        Assert.True(vm.HasTrack);
        Assert.Equal("Commando", vm.TrackTitle);
        Assert.Equal("Rob Hubbard", vm.TrackAuthor);
        Assert.Equal("1985 Elite", vm.TrackReleased);
        Assert.Contains("Sid", vm.TrackChipBadge, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("1 / 3", vm.SubtuneText);
        Assert.Equal(3, vm.VoiceMeters.Count);
        Assert.NotNull(vm.Scope);
        Assert.Equal(4, vm.Scope.LaneCount); // Mix + 3 SID voices
        Assert.Equal("Mix", vm.Scope.LaneNames[0]);
        Assert.Equal(ScopeTriggerMode.Rising, vm.TriggerMode);
        vm.TriggerEnabled = false;
        Assert.Equal(ScopeTriggerMode.Off, vm.TriggerMode);
        Assert.NotEmpty(vm.Registers);

        Assert.True(vm.CanSelectChipRevision);
        Assert.Equal(["Auto", "MOS 6581", "MOS 8580"], vm.AvailableChipRevisions);
        Assert.Equal("Auto", vm.SelectedChipRevision);

        vm.SelectedChipRevision = "MOS 8580";
        Assert.Contains("[MOS 8580]", vm.TrackChipBadge, StringComparison.Ordinal);

        vm.SelectedChipRevision = "MOS 6581";
        Assert.Contains("[MOS 6581]", vm.TrackChipBadge, StringComparison.Ordinal);

        vm.VolumePercent = 40;
        Assert.Equal("Audio • 40%", vm.AudioBadgeText);
        vm.ToggleMuteCommand.Execute(null);
        Assert.True(vm.IsMuted);
        Assert.Equal("Audio • Muted", vm.AudioBadgeText);
        vm.ToggleMuteCommand.Execute(null);
        Assert.False(vm.IsMuted);
        Assert.Equal("Audio • 40%", vm.AudioBadgeText);

        vm.NextSubtuneCommand.Execute(null);
        Assert.Equal("2 / 3", vm.SubtuneText);

        vm.PreviousSubtuneCommand.Execute(null);
        Assert.Equal("1 / 3", vm.SubtuneText);

        await settings.SaveAsync(settings.Current with { AudioMuted = true });
        Assert.Equal("Audio • Muted", vm.AudioBadgeText);
    }

    [Fact]
    public void MusicFormatRegistry_SupportsPluggingInFutureSoundChipsWithoutChangingViewModel()
    {
        MusicFormatRegistry registry = new([new SidFormat(), new DummyAyMusicFormat()]);
        using MusicViewModel vm = new(registry, new InMemoryUserSettingsService(), new StubLocalizationService());

        Assert.Contains("AY Test (.ay)", vm.SupportedFormatsSummary, StringComparison.Ordinal);
        Assert.True(vm.LoadTrackBytes("chronos.ay", [0x01, 0x02], autoPlay: false));
        Assert.Equal("Spectrum Tune", vm.TrackTitle);
        Assert.Equal("Tim Follin", vm.TrackAuthor);
        Assert.Contains("Ay", vm.TrackChipBadge, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, vm.VoiceMeters.Count);
        Assert.Equal(2, vm.Registers.Count);
    }

    /// <summary>Utwór, który kończy się po pierwszym bloku audio (jak format bez zapętlenia).</summary>
    private sealed class EndingFormat : IMusicFormat
    {
        public EndingPlayer? Player { get; private set; }
        public string Name => "Ending Test";
        public MusicChip Chip => MusicChip.Ay;
        public IReadOnlyList<string> Extensions => [".end"];
        public bool Probe(ReadOnlySpan<byte> data, string fileName) => true;
        public IMusicPlayer Load(byte[] data, string fileName) => Player = new EndingPlayer();

        public sealed class EndingPlayer : IMusicPlayer
        {
            public int Restarts { get; private set; }
            public MusicInfo Info { get; } = new("Ends", "", "", "Ending Test", MusicChip.Ay, 1, 1, null);
            public int SampleRate => 44_100;
            public IReadOnlyList<string> VoiceNames { get; } = ["Channel A"];
            public int CurrentSong => 1;
            public void SelectSong(int song) { }
            public void Restart() { Restarts++; Ended = false; }
            public TimeSpan Position => TimeSpan.Zero;
            public bool Ended { get; private set; }
            public void Render(short[] master, short[][]? voices, int count)
            {
                Array.Clear(master, 0, count);
                Ended = true;
            }

            public IReadOnlyList<(string Name, byte Value)> ReadRegisters() => [];
            public void Dispose() { }
        }
    }

    /// <summary>A player that is 75 seconds in, with no UI timer ticking: GetState must still report that.</summary>
    private sealed class PositionFormat : IMusicFormat
    {
        public string Name => "Position Test";
        public MusicChip Chip => MusicChip.Ay;
        public IReadOnlyList<string> Extensions => [".pos"];
        public bool Probe(ReadOnlySpan<byte> data, string fileName) => true;
        public IMusicPlayer Load(byte[] data, string fileName) => new PositionPlayer();

        private sealed class PositionPlayer : IMusicPlayer
        {
            public MusicInfo Info { get; } = new("Clock", "", "", "Position Test", MusicChip.Ay, 1, 1, null);
            public int SampleRate => 44_100;
            public int CurrentSong => 1;
            public TimeSpan Position => TimeSpan.FromSeconds(75);
            public bool Ended => false;
            public IReadOnlyList<string> VoiceNames { get; } = ["Channel A"];
            public void SelectSong(int song) { }
            public void Restart() { }
            public void Render(short[] master, short[][]? voices, int count) => Array.Clear(master, 0, count);
            public IReadOnlyList<(string Name, byte Value)> ReadRegisters() => [];
            public void Dispose() { }
        }
    }

    [Fact]
    public void GetState_ReportsThePlayersLivePosition_NotTheCachedTimelineText()
    {
        using MusicViewModel vm = new(new MusicFormatRegistry([new PositionFormat()]), new InMemoryUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.LoadTrackBytes("clock.pos", [1], autoPlay: false));

        Assert.Equal("01:15", vm.GetState().Position);
    }

    private static void RenderOneAudioBlock(MusicViewModel vm) =>
        typeof(MusicViewModel).GetMethod("RenderAudioBlock", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [new short[64], 64]);

    [Fact]
    public void Looping_RestartsEndedTrack_OnlyWhenLoopIsOn()
    {
        EndingFormat format = new();
        using MusicViewModel vm = new(new MusicFormatRegistry([format]), new InMemoryUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.LoadTrackBytes("tune.end", [1], autoPlay: false));
        EndingFormat.EndingPlayer player = format.Player!;

        RenderOneAudioBlock(vm);
        RenderOneAudioBlock(vm);
        Assert.Equal(0, player.Restarts);

        vm.SetLooping(true);
        RenderOneAudioBlock(vm);
        Assert.Equal(1, player.Restarts);
        Assert.True(vm.GetState().IsLooping);
    }

    [Fact]
    public void LoadTrackBytes_ExplainsRecognisedButUnsupportedExtension()
    {
        using MusicViewModel vm = new(new MusicFormatRegistry([new SidFormat()]), new InMemoryUserSettingsService(), new StubLocalizationService());

        Assert.False(vm.LoadTrackBytes("ripped.sndh", [1, 2, 3]));
        Assert.False(vm.HasTrack);
        Assert.Equal("Music_Unsupported_Sndh", vm.StatusMessage);

        Assert.False(vm.LoadTrackBytes("notes.txt", [1, 2, 3]));
        Assert.NotEqual("Music_Unsupported_Sndh", vm.StatusMessage);
    }

    [Fact]
    public void GetState_ReportsTrackLoopAndSubtune_AndTransportChangesSubtune()
    {
        using MusicViewModel vm = new(new MusicFormatRegistry([new SidFormat()]), new InMemoryUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.LoadTrackBytes("commando.sid", BuildMinimalPsid("Commando", "Rob Hubbard", "1985", songs: 3), autoPlay: false));
        vm.SetLooping(true);

        MusicPlaybackState state = vm.GetState();
        Assert.True(state.HasTrack);
        Assert.False(state.IsPlaying);
        Assert.True(state.IsLooping);
        Assert.Equal("Commando", state.Title);
        Assert.Equal(1, state.CurrentSubtune);
        Assert.Equal(3, state.SubtuneCount);
        Assert.Contains(".sid", state.SupportedExtensions); // the MCP tool reads the accepted formats from here

        vm.Transport(MusicTransportAction.NextSubtune);
        Assert.Equal(2, vm.GetState().CurrentSubtune);
    }

    [Fact]
    public void MusicModule_RegistersPaulaModAndSvxFormats_AndViewModelLoadsThem()
    {
        ServiceCollection services = new();
        new MusicModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider sp = services.BuildServiceProvider();
        MusicFormatRegistry registry = sp.GetRequiredService<MusicFormatRegistry>();

        Assert.Contains(".mod", registry.AllExtensions);
        Assert.Contains(".8svx", registry.AllExtensions);
        Assert.Contains(".iff", registry.AllExtensions);

        // Minimal valid 4-channel M.K. MOD
        byte[] mod = new byte[1084 + 1024 + 4];
        Encoding.ASCII.GetBytes("Paula Tune").CopyTo(mod, 0);
        mod[20 + 22] = 0x00; mod[20 + 23] = 0x02; // sample 1: 2 words (4 bytes)
        mod[20 + 25] = 64;                        // volume 64
        mod[950] = 1;                             // song length = 1
        Encoding.ASCII.GetBytes("M.K.").CopyTo(mod, 1080);

        using MusicViewModel vm = new(registry, new InMemoryUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.LoadTrackBytes("tune.mod", mod, autoPlay: false));
        Assert.True(vm.HasTrack);
        Assert.Equal("Paula Tune", vm.TrackTitle);
        Assert.Contains("Paula", vm.TrackChipBadge);
        Assert.Equal(4, vm.VoiceMeters.Count);
        Assert.True(vm.CanSelectChipRevision);
    }

    [Fact]
    public void TrackSubtitle_JoinsPresentMetadataAndOmitsPlaceholderDashes()
    {
        using MusicViewModel vm = new(new MusicFormatRegistry([new SidFormat()]), new InMemoryUserSettingsService(), new StubLocalizationService());

        Assert.True(vm.LoadTrackBytes("both.sid", BuildMinimalPsid("Commando", "Rob Hubbard", "1985 Elite"), autoPlay: false));
        Assert.Equal("Rob Hubbard • 1985 Elite", vm.TrackSubtitle);

        Assert.True(vm.LoadTrackBytes("author_only.sid", BuildMinimalPsid("Solo", "Martin Galway", ""), autoPlay: false));
        Assert.Equal("Martin Galway", vm.TrackSubtitle);

        Assert.True(vm.LoadTrackBytes("released_only.sid", BuildMinimalPsid("Promo", "", "1988 Ocean"), autoPlay: false));
        Assert.Equal("1988 Ocean", vm.TrackSubtitle);

        Assert.True(vm.LoadTrackBytes("none.sid", BuildMinimalPsid("Unknown", "", ""), autoPlay: false));
        Assert.Equal(string.Empty, vm.TrackSubtitle);
        Assert.Equal("—", vm.TrackAuthor);
        Assert.Equal("—", vm.TrackReleased);
    }

    [Fact]
    public void PlaylistNavigation_CanExecuteAndWrapsAround()
    {
        using MusicViewModel vm = new(new MusicFormatRegistry([new SidFormat()]), new InMemoryUserSettingsService(), new StubLocalizationService());

        Assert.False(vm.HasPlaylistItems);
        Assert.False(vm.PreviousTrackCommand.CanExecute(null));
        Assert.False(vm.NextTrackCommand.CanExecute(null));

        MusicPlaylistItem track1 = new("nonexistent-1.sid", "track1.sid");
        MusicPlaylistItem track2 = new("nonexistent-2.sid", "track2.sid");
        MusicPlaylistItem track3 = new("nonexistent-3.sid", "track3.sid");

        vm.Playlist.Add(track1);
        Assert.True(vm.HasPlaylistItems);
        Assert.False(vm.PreviousTrackCommand.CanExecute(null));
        Assert.False(vm.NextTrackCommand.CanExecute(null));

        vm.Playlist.Add(track2);
        vm.Playlist.Add(track3);
        Assert.True(vm.PreviousTrackCommand.CanExecute(null));
        Assert.True(vm.NextTrackCommand.CanExecute(null));

        vm.SelectedPlaylistItem = track1;

        vm.PreviousTrackCommand.Execute(null);
        Assert.Equal(track3, vm.SelectedPlaylistItem);

        vm.NextTrackCommand.Execute(null);
        Assert.Equal(track1, vm.SelectedPlaylistItem);

        vm.NextTrackCommand.Execute(null);
        Assert.Equal(track2, vm.SelectedPlaylistItem);

        vm.ClearPlaylistCommand.Execute(null);
        Assert.False(vm.HasPlaylistItems);
        Assert.False(vm.PreviousTrackCommand.CanExecute(null));
        Assert.False(vm.NextTrackCommand.CanExecute(null));
    }

    private sealed class DummyChipTester(string id, string name, string chip) : ISoundChipTester
    {
        public string Id => id;
        public string Name => name;
        public string Chip => chip;
        public IReadOnlyList<string> Presets { get; } = ["Default"];
        public IReadOnlyList<SoundChipParameter> GetParameters() => [];
        public bool SetParameter(string key, double value) => false;
        public bool ApplyPreset(string name) => false;
        public void NoteOn(int midiNote) { }
        public void NoteOff(int midiNote) { }
        public void AllNotesOff() { }
        public void Render(Span<float> destination, int sampleRate) => destination.Clear();
    }

    [Fact]
    public void MusicModuleExposesOnlyOneNavItemAndAutoDiscoversFormats()
    {
        MusicModule module = new();
        IReadOnlyList<WpfApp4.Modules.ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal(MusicModule.ModuleId, nav[0].Id);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, InMemoryUserSettingsService>();
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        MusicFormatRegistry registry = provider.GetRequiredService<MusicFormatRegistry>();
        Assert.Contains(registry.Formats, static f => f.Extensions.Contains(".sid"));
        Assert.Contains(registry.Formats, static f => f.Extensions.Contains(".mod"));
        Assert.Contains(registry.Formats, static f => f.Extensions.Contains(".imf"));
        Assert.Contains(registry.Formats, static f => f.Extensions.Contains(".sap"));
        Assert.Contains(registry.Formats, static f => f.Extensions.Contains(".ym"));

        MusicViewModel vm = provider.GetRequiredService<MusicViewModel>();
        Assert.True(vm.HasChipTesters);
        Assert.Single(vm.AvailableChipTesters);
        Assert.Equal("adlib", vm.AvailableChipTesters[0].Id);
        Assert.NotNull(vm.SelectedTesterViewModel);
    }

    [Fact]
    public void SoundChipTesterRegistryDeduplicatesAndExtendsMusicViewModel()
    {
        SoundChipTesterRegistry registry = new(
        [
            new DummyChipTester("sid", "SID Tester", "MOS 6581/8580"),
            new DummyChipTester("SID", "Duplicate", "MOS 6581"),
            new DummyChipTester("ay", "AY Tester", "AY-3-8910")
        ]);
        Assert.Equal(2, registry.Testers.Count);

        using MusicViewModel vm = new(
            new MusicFormatRegistry([new SidFormat()]),
            new InMemoryUserSettingsService(),
            new StubLocalizationService(),
            testerRegistry: registry);
        Assert.True(vm.HasChipTesters);
        Assert.Equal(2, vm.AvailableChipTesters.Count);
        Assert.Equal("sid", vm.SelectedChipTester!.Id);
    }
}
