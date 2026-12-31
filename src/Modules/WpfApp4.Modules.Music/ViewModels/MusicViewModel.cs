using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Modules.Music.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed record MusicPlaylistItem(string FilePath, string FileName);

/// <summary>One selectable sound-chip tester inside the Music view's Chip Testers tab.</summary>
public sealed record ChipTesterOption(string Id, string DisplayName, object ViewModel)
{
    public override string ToString() => DisplayName;
}

public sealed partial class VoiceMeterItem : ObservableObject
{
    public VoiceMeterItem(string name) => Name = name;

    public string Name { get; }

    [ObservableProperty]
    public partial double LevelPercent { get; set; }
}

public sealed partial class ChipRegisterItem : ObservableObject
{
    public ChipRegisterItem(string name, byte value)
    {
        Name = name;
        HexValue = string.Create(CultureInfo.InvariantCulture, $"${value:X2}");
    }

    public string Name { get; }

    [ObservableProperty]
    public partial string HexValue { get; set; }
}

/// <summary>
/// Chip-agnostic retro music player driven by <see cref="MusicFormatRegistry"/> (SID today; AY, AdLib, Pokey, Trackers via DI).
/// </summary>
public sealed partial class MusicViewModel : ViewModelBase, IDisposable, IMusicPlaybackController
{
    private readonly MusicFormatRegistry _registry;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly WinMmMusicStreamPlayer _audioPlayer;
    private readonly DispatcherTimer? _uiTimer;
    private readonly object _playerLock = new();
    private IMusicPlayer? _activePlayer;
    private ScopeBuffer? _scopeBuffer;
    private short[][]? _voiceBuffers;
    private double[] _latestVoiceLevels = [];
    private string? _currentAudioDeviceId;
    private string? _preferredChipRevision;
    private bool _syncingChipRevision;
    private bool _disposed;

    public MusicViewModel(
        MusicFormatRegistry registry,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        AdLibTesterViewModel? adLibTester = null,
        SoundChipTesterRegistry? testerRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _registry = registry;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _audioPlayer = new WinMmMusicStreamPlayer(RenderAudioBlock, sampleRate: 44_100);

        if (adLibTester is not null)
        {
            AvailableChipTesters.Add(new ChipTesterOption("adlib", "AdLib / OPL2 (YM3812)", adLibTester));
        }

        if (testerRegistry is not null)
        {
            foreach (ISoundChipTester tester in testerRegistry.Testers)
            {
                if (AvailableChipTesters.Any(existing => string.Equals(existing.Id, tester.Id, StringComparison.OrdinalIgnoreCase)))
                    continue;
                AvailableChipTesters.Add(new ChipTesterOption(tester.Id, $"{tester.Name} ({tester.Chip})", tester));
            }
        }

        SelectedChipTester = AvailableChipTesters.FirstOrDefault();

        SupportedFormatsSummary = string.Join("  •  ", _registry.Formats.Select(f => $"{f.Name} ({string.Join('/', f.Extensions)})"));
        SyncAudioFromSettings(_userSettingsService.Current);

        _userSettingsService.SettingsChanged += OnUserSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
        Playlist.CollectionChanged += (_, _) =>
        {
            PreviousTrackCommand.NotifyCanExecuteChanged();
            NextTrackCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HasPlaylistItems));
        };

        Dispatcher? uiDispatcher = Application.Current?.Dispatcher ?? Dispatcher.FromThread(Thread.CurrentThread);
        if (uiDispatcher is not null)
        {
            _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Render, OnUiTick, uiDispatcher);
            _uiTimer.Stop();
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Music_Title");

    public string SupportedFormatsSummary { get; }

    public ObservableCollection<ChipTesterOption> AvailableChipTesters { get; } = [];

    public bool HasChipTesters => AvailableChipTesters.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTesterViewModel))]
    public partial ChipTesterOption? SelectedChipTester { get; set; }

    public object? SelectedTesterViewModel => SelectedChipTester?.ViewModel;

    public ObservableCollection<MusicPlaylistItem> Playlist { get; } = [];

    public bool HasPlaylistItems => Playlist.Count > 0;

    public ObservableCollection<VoiceMeterItem> VoiceMeters { get; } = [];

    public ObservableCollection<ChipRegisterItem> Registers { get; } = [];

    public ObservableCollection<string> AvailableChipRevisions { get; } = [];

    [ObservableProperty]
    public partial string? SelectedChipRevision { get; set; }

    [ObservableProperty]
    public partial bool CanSelectChipRevision { get; set; }

    [ObservableProperty]
    public partial MusicPlaylistItem? SelectedPlaylistItem { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TogglePlayPauseCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviousSubtuneCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextSubtuneCommand))]
    public partial bool HasTrack { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    /// <summary>Po końcu utworu wraca na początek (dla utworów bez końca bez znaczenia).</summary>
    [ObservableProperty]
    public partial bool IsLooping { get; set; }

    [ObservableProperty]
    public partial string TrackTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TrackAuthor { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TrackReleased { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TrackSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TrackChipBadge { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubtuneText { get; set; } = "0 / 0";

    [ObservableProperty]
    public partial string PositionText { get; set; } = "00:00";

    [ObservableProperty]
    public partial string AudioBadgeText { get; set; } = "Audio • 80%";

    [ObservableProperty]
    public partial int VolumePercent { get; set; } = 80;

    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    [ObservableProperty]
    public partial ScopeBuffer? Scope { get; set; }

    [ObservableProperty]
    public partial double WindowMilliseconds { get; set; } = 20.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TriggerMode))]
    public partial bool TriggerEnabled { get; set; } = true;

    public ScopeTriggerMode TriggerMode => TriggerEnabled ? ScopeTriggerMode.Rising : ScopeTriggerMode.Off;

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    public override void OnNavigatedTo()
    {
        SyncAudioFromSettings(_userSettingsService.Current);
        _uiTimer?.Start();
    }

    public override void OnNavigatedFrom()
    {
        _uiTimer?.Stop();
        _audioPlayer.SetPaused(true);
        IsPlaying = false;
    }

    partial void OnSelectedPlaylistItemChanged(MusicPlaylistItem? value)
    {
        if (value is not null && File.Exists(value.FilePath))
        {
            LoadTrackBytes(value.FileName, File.ReadAllBytes(value.FilePath), autoPlay: true);
        }
    }

    public bool LoadTrackBytes(string fileName, byte[] data, bool autoPlay = true)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            IMusicPlayer next = _registry.Load(data, fileName);
            List<string> laneNames = ["Mix", .. next.VoiceNames];
            ScopeBuffer nextScope = new(laneNames, next.SampleRate);
            lock (_playerLock)
            {
                _activePlayer?.Dispose();
                _activePlayer = next;
                _scopeBuffer = nextScope;
                int voiceCount = next.VoiceNames.Count;
                _voiceBuffers = new short[voiceCount][];
                for (int i = 0; i < voiceCount; i++) _voiceBuffers[i] = new short[2048];
                _latestVoiceLevels = new double[voiceCount];
            }

            Scope = nextScope;

            MusicInfo info = next.Info;
            HasTrack = true;
            TrackTitle = string.IsNullOrWhiteSpace(info.Title) ? Path.GetFileNameWithoutExtension(fileName) : info.Title;
            TrackAuthor = string.IsNullOrWhiteSpace(info.Author) ? "—" : info.Author;
            TrackReleased = string.IsNullOrWhiteSpace(info.Released) ? "—" : info.Released;
            TrackSubtitle = BuildTrackSubtitle(TrackAuthor, TrackReleased);
            TrackChipBadge = BuildChipBadge(info, next);
            SubtuneText = string.Create(CultureInfo.InvariantCulture, $"{next.CurrentSong} / {info.Songs}");
            PositionText = "00:00";
            StatusMessage = null;

            SyncChipRevisionOptions(next);

            VoiceMeters.Clear();
            foreach (string voiceName in next.VoiceNames)
            {
                VoiceMeters.Add(new VoiceMeterItem(voiceName));
            }

            RefreshRegisters(next);

            if (autoPlay)
            {
                IsPlaying = true;
                _audioPlayer.SetPaused(false);
                _audioPlayer.Start();
            }

            return true;
        }
        catch (Exception ex) when (ex is MusicFormatException or IOException or InvalidDataException or ArgumentException)
        {
            StatusMessage = ex is MusicFormatException { Extension: { } extension } && UnsupportedReasonKey(extension) is { } key
                ? _localizationService.Format(key, Path.GetFileName(fileName))
                : ex.Message;
            return false;
        }
    }

    /// <summary>Komunikat z powodem dla rozpoznawanych, ale nieobsługiwanych rozszerzeń (klucz napisu; null dla innych).</summary>
    private static string? UnsupportedReasonKey(string extension) => extension switch
    {
        ".sndh" => "Music_Unsupported_Sndh",
        ".mus" => "Music_Unsupported_Mus",
        ".str" => "Music_Unsupported_Str",
        ".aks" => "Music_Unsupported_Aks",
        ".asc" => "Music_Unsupported_Asc",
        ".sqt" => "Music_Unsupported_Sqt",
        ".psc" => "Music_Unsupported_Psc",
        ".pt1" => "Music_Unsupported_Pt1",
        ".stp" => "Music_Unsupported_Stp",
        _ => null,
    };

    private static string FormatPosition(TimeSpan position) => string.Create(CultureInfo.InvariantCulture, $"{position:mm\\:ss}");

    public MusicPlaybackState GetState()
    {
        lock (_playerLock)
        {
            return new MusicPlaybackState(
                HasTrack,
                IsPlaying,
                IsLooping,
                TrackTitle,
                _activePlayer?.CurrentSong ?? 0,
                _activePlayer?.Info.Songs ?? 0,
                _activePlayer is { } player ? FormatPosition(player.Position) : "00:00", // live, not the UI tick's cached text
                StatusMessage,
                _registry.AllExtensions);
        }
    }

    public bool LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return LoadTrackBytes(Path.GetFileName(path), File.ReadAllBytes(path), autoPlay: true);
    }

    public void Transport(MusicTransportAction action)
    {
        switch (action)
        {
            case MusicTransportAction.Play:
                if (HasTrack && !IsPlaying) TogglePlayPause();
                break;
            case MusicTransportAction.Pause:
                if (IsPlaying) TogglePlayPause();
                break;
            case MusicTransportAction.Stop:
                if (HasTrack) Stop();
                break;
            case MusicTransportAction.Restart:
                if (HasTrack) Restart();
                break;
            case MusicTransportAction.PreviousSubtune:
                if (HasTrack) PreviousSubtune();
                break;
            case MusicTransportAction.NextSubtune:
                if (HasTrack) NextSubtune();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    public void SetLooping(bool enabled) => IsLooping = enabled;

    [RelayCommand]
    private void OpenTracks()
    {
        string allExts = string.Join(";", _registry.AllExtensions.Select(e => $"*{e}"));
        string perFormat = string.Join("|", _registry.Formats.Select(f => $"{f.Name} ({string.Join(", ", f.Extensions)})|{string.Join(";", f.Extensions.Select(e => $"*{e}"))}"));

        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Music_OpenDialogTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("music") ?? string.Empty,
            Multiselect = true,
            Filter = $"All supported music ({allExts})|{allExts}|{perFormat}|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog) && dialog.FileNames.Length > 0)
        {
            MusicPlaylistItem? firstAdded = null;
            foreach (string file in dialog.FileNames)
            {
                MusicPlaylistItem item = new(file, Path.GetFileName(file));
                Playlist.Add(item);
                firstAdded ??= item;
            }

            SelectedPlaylistItem = firstAdded;
        }
    }

    [RelayCommand(CanExecute = nameof(HasTrack))]
    private void TogglePlayPause()
    {
        IsPlaying = !IsPlaying;
        _audioPlayer.SetPaused(!IsPlaying);
        if (IsPlaying) _audioPlayer.Start();
    }

    [RelayCommand(CanExecute = nameof(HasTrack))]
    private void Stop()
    {
        IsPlaying = false;
        _audioPlayer.SetPaused(true);
        lock (_playerLock)
        {
            _activePlayer?.Restart();
            _scopeBuffer?.Clear();
            Array.Clear(_latestVoiceLevels);
        }

        PositionText = "00:00";
        foreach (VoiceMeterItem m in VoiceMeters) m.LevelPercent = 0;
    }

    [RelayCommand(CanExecute = nameof(HasTrack))]
    private void Restart()
    {
        lock (_playerLock)
        {
            _activePlayer?.Restart();
        }

        PositionText = "00:00";
    }

    [RelayCommand(CanExecute = nameof(CanStepSubtune))]
    private void PreviousSubtune()
    {
        lock (_playerLock)
        {
            if (_activePlayer is null) return;
            int prev = _activePlayer.CurrentSong > 1 ? _activePlayer.CurrentSong - 1 : _activePlayer.Info.Songs;
            _activePlayer.SelectSong(prev);
            SubtuneText = string.Create(CultureInfo.InvariantCulture, $"{_activePlayer.CurrentSong} / {_activePlayer.Info.Songs}");
        }
    }

    [RelayCommand(CanExecute = nameof(CanStepSubtune))]
    private void NextSubtune()
    {
        lock (_playerLock)
        {
            if (_activePlayer is null) return;
            int next = _activePlayer.CurrentSong < _activePlayer.Info.Songs ? _activePlayer.CurrentSong + 1 : 1;
            _activePlayer.SelectSong(next);
            SubtuneText = string.Create(CultureInfo.InvariantCulture, $"{_activePlayer.CurrentSong} / {_activePlayer.Info.Songs}");
        }
    }

    private bool CanStepSubtune() => HasTrack;

    [RelayCommand(CanExecute = nameof(CanStepPlaylist))]
    private void PreviousTrack()
    {
        if (Playlist.Count <= 1) return;
        int currentIndex = SelectedPlaylistItem is not null ? Playlist.IndexOf(SelectedPlaylistItem) : -1;
        int prevIndex = currentIndex < 0
            ? Playlist.Count - 1
            : (currentIndex - 1 + Playlist.Count) % Playlist.Count;
        SelectedPlaylistItem = Playlist[prevIndex];
    }

    [RelayCommand(CanExecute = nameof(CanStepPlaylist))]
    private void NextTrack()
    {
        if (Playlist.Count <= 1) return;
        int currentIndex = SelectedPlaylistItem is not null ? Playlist.IndexOf(SelectedPlaylistItem) : -1;
        int nextIndex = currentIndex < 0
            ? 0
            : (currentIndex + 1) % Playlist.Count;
        SelectedPlaylistItem = Playlist[nextIndex];
    }

    private bool CanStepPlaylist() => Playlist.Count > 1;

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    partial void OnVolumePercentChanged(int value)
    {
        int clamped = Math.Clamp(value, 0, 100);
        if (clamped != value)
        {
            VolumePercent = clamped;
            return;
        }

        ApplyAudioOutput();
    }

    partial void OnIsMutedChanged(bool value) => ApplyAudioOutput();

    partial void OnSelectedChipRevisionChanged(string? value)
    {
        if (_syncingChipRevision || string.IsNullOrWhiteSpace(value)) return;
        _preferredChipRevision = value;
        lock (_playerLock)
        {
            if (_activePlayer is IChipRevisionSelectable selectable)
            {
                selectable.SelectChipRevision(value);
                TrackChipBadge = BuildChipBadge(_activePlayer.Info, _activePlayer);
            }
        }
    }

    private void SyncChipRevisionOptions(IMusicPlayer player)
    {
        _syncingChipRevision = true;
        try
        {
            AvailableChipRevisions.Clear();
            if (player is IChipRevisionSelectable selectable)
            {
                foreach (string rev in selectable.AvailableChipRevisions)
                {
                    AvailableChipRevisions.Add(rev);
                }

                string target = _preferredChipRevision is not null && selectable.AvailableChipRevisions.Contains(_preferredChipRevision)
                    ? _preferredChipRevision
                    : selectable.SelectedChipRevision;

                selectable.SelectChipRevision(target);
                SelectedChipRevision = target;
                CanSelectChipRevision = AvailableChipRevisions.Count > 1;
                TrackChipBadge = BuildChipBadge(player.Info, player);
            }
            else
            {
                SelectedChipRevision = null;
                CanSelectChipRevision = false;
            }
        }
        finally
        {
            _syncingChipRevision = false;
        }
    }

    private static string BuildTrackSubtitle(string author, string released)
    {
        bool hasAuthor = !string.IsNullOrWhiteSpace(author) && author != "—";
        bool hasReleased = !string.IsNullOrWhiteSpace(released) && released != "—";
        return (hasAuthor, hasReleased) switch
        {
            (true, true) => $"{author} • {released}",
            (true, false) => author,
            (false, true) => released,
            (false, false) => string.Empty,
        };
    }

    private static string BuildChipBadge(MusicInfo info, IMusicPlayer player)
    {
        string revSuffix = player is IChipRevisionSelectable sel && !string.Equals(sel.SelectedChipRevision, "Auto", StringComparison.OrdinalIgnoreCase)
            ? $" [{sel.SelectedChipRevision}]"
            : string.Empty;
        return $"{info.Chip}{revSuffix} • {info.Format}" + (string.IsNullOrWhiteSpace(info.Details) ? string.Empty : $" • {info.Details}");
    }

    [RelayCommand]
    private void ClearPlaylist()
    {
        Playlist.Clear();
        SelectedPlaylistItem = null;
    }

    // perf-reviewed 2026-12-02: nowy koszt to dwa odczyty pól (IsLooping, Ended) na blok audio, nie na próbkę; bez alokacji.
    // Czasu nie mierzono: zmiana jest poniżej szumu względem Render. Pętla próbek nie była zmieniana.
    private void RenderAudioBlock(short[] master, int count)
    {
        lock (_playerLock)
        {
            if (_activePlayer is null)
            {
                Array.Clear(master, 0, count);
                return;
            }

            if (_voiceBuffers is not null && _voiceBuffers.Length > 0 && _voiceBuffers[0].Length < count)
            {
                for (int i = 0; i < _voiceBuffers.Length; i++)
                    _voiceBuffers[i] = new short[count];
            }

            // perf-todo: po końcu utworu restart następuje dopiero w kolejnym bloku, więc ogon bieżącego bloku to cisza (do jednego bufora WinMM).
            // Płynne zapętlenie: formaty powinny same wracać na pętlę (jak IAyFrameSource), wtedy ta gałąź znika.
            if (IsLooping && _activePlayer.Ended) _activePlayer.Restart();
            _activePlayer.Render(master, _voiceBuffers, count);
            _scopeBuffer?.Write(0, master.AsSpan(0, count));

            if (_voiceBuffers is not null)
            {
                for (int v = 0; v < _voiceBuffers.Length && v < _latestVoiceLevels.Length; v++)
                {
                    short[] buf = _voiceBuffers[v];
                    _scopeBuffer?.Write(v + 1, buf.AsSpan(0, count));
                    int peak = 0;
                    for (int i = 0; i < count; i++)
                    {
                        int abs = Math.Abs((int)buf[i]);
                        if (abs > peak) peak = abs;
                    }

                    _latestVoiceLevels[v] = Math.Clamp(peak / 24000.0 * 100.0, 0.0, 100.0);
                }
            }
        }
    }

    private void OnUiTick(object? sender, EventArgs e)
    {
        if (_disposed) return;

        TimeSpan pos;
        double[] levels;
        IReadOnlyList<(string Name, byte Value)>? regs = null;

        lock (_playerLock)
        {
            if (_activePlayer is null) return;
            pos = _activePlayer.Position;
            levels = [.. _latestVoiceLevels];
            regs = _activePlayer.ReadRegisters();
        }

        PositionText = FormatPosition(pos);
        for (int i = 0; i < VoiceMeters.Count && i < levels.Length; i++)
        {
            VoiceMeters[i].LevelPercent = levels[i];
        }

        if (regs is not null)
        {
            if (Registers.Count != regs.Count)
            {
                Registers.Clear();
                foreach ((string name, byte val) in regs) Registers.Add(new ChipRegisterItem(name, val));
            }
            else
            {
                for (int i = 0; i < regs.Count; i++)
                    Registers[i].HexValue = string.Create(CultureInfo.InvariantCulture, $"${regs[i].Value:X2}");
            }
        }
    }

    private void RefreshRegisters(IMusicPlayer player)
    {
        Registers.Clear();
        foreach ((string name, byte val) in player.ReadRegisters())
        {
            Registers.Add(new ChipRegisterItem(name, val));
        }
    }

    private void OnUserSettingsChanged(object? sender, UserSettings settings) => SyncAudioFromSettings(settings);

    private void SyncAudioFromSettings(UserSettings settings)
    {
        _currentAudioDeviceId = settings.AudioDeviceId;
        int vol = Math.Clamp(settings.AudioVolumePercent, 0, 100);
        bool muted = settings.AudioMuted;

        void ApplyOnUi()
        {
            VolumePercent = vol;
            IsMuted = muted;
            ApplyAudioOutput();
        }

        Dispatcher? d = Application.Current?.Dispatcher;
        if (d is null || d.CheckAccess()) ApplyOnUi();
        else if (!d.HasShutdownStarted) d.BeginInvoke(ApplyOnUi);
    }

    private void ApplyAudioOutput()
    {
        int clamped = Math.Clamp(VolumePercent, 0, 100);
        _audioPlayer.UpdateSettings(_currentAudioDeviceId, clamped, IsMuted);
        AudioBadgeText = IsMuted
            ? "Audio • Muted"
            : string.Create(CultureInfo.InvariantCulture, $"Audio • {clamped}%");
    }

    private void OnLanguageChanged(object? sender, CultureInfo e) => OnPropertyChanged(nameof(Title));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _uiTimer?.Stop();
        _audioPlayer.Dispose();
        lock (_playerLock)
        {
            _activePlayer?.Dispose();
            _activePlayer = null;
        }

        _userSettingsService.SettingsChanged -= OnUserSettingsChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
