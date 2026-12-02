using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.Music.AdLib;
using WpfApp4.Modules.Music.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Parametry jednego operatora (suwaki widoku i narzędzie MCP).</summary>
public sealed partial class AdLibOperatorViewModel : ObservableObject
{
    [ObservableProperty] public partial int Multiplier { get; set; } = 1;
    [ObservableProperty] public partial int Ksl { get; set; }
    [ObservableProperty] public partial int TotalLevel { get; set; }
    [ObservableProperty] public partial int Attack { get; set; } = 15;
    [ObservableProperty] public partial int Decay { get; set; }
    [ObservableProperty] public partial int SustainLevel { get; set; }
    [ObservableProperty] public partial int Release { get; set; } = 7;
    [ObservableProperty] public partial int Waveform { get; set; }
    [ObservableProperty] public partial bool Tremolo { get; set; }
    [ObservableProperty] public partial bool Vibrato { get; set; }
    [ObservableProperty] public partial bool Sustained { get; set; } = true;
    [ObservableProperty] public partial bool Ksr { get; set; }

    public AdLibOperator ToOperator() => new(Multiplier, Ksl, TotalLevel, Attack, Decay, SustainLevel, Release, Waveform, Tremolo, Vibrato, Sustained, Ksr);

    public AdLibOperatorSnapshot ToSnapshot() => new(Multiplier, Ksl, TotalLevel, Attack, Decay, SustainLevel, Release, Waveform, Tremolo, Vibrato, Sustained, Ksr);

    public void Load(AdLibOperator op)
    {
        Multiplier = op.Multiplier; Ksl = op.Ksl; TotalLevel = op.TotalLevel; Attack = op.Attack; Decay = op.Decay; SustainLevel = op.SustainLevel;
        Release = op.Release; Waveform = op.Waveform; Tremolo = op.Tremolo; Vibrato = op.Vibrato; Sustained = op.Sustained; Ksr = op.Ksr;
    }
}

/// <summary>Jeden głos na liście widoku („1: C4” albo „1: -”).</summary>
public sealed partial class AdLibVoiceItem : ObservableObject
{
    [ObservableProperty] public partial string Label { get; set; } = "-";
}

/// <summary>
/// Zakładka „Tester AdLib”: instrument grający na samym układzie YM3812 (bez emulowanego PC). Klawiatura ekranowa
/// i sterowanie MCP idą tą samą drogą: <see cref="NoteOn"/>. Dźwięk generuje <see cref="AdLibSynth"/>, wysyłany przez <see cref="IAdLibAudioOutput"/>.
/// </summary>
public sealed partial class AdLibTesterViewModel : ViewModelBase, IDisposable, IAdLibTesterController
{
    public const int MaxOctave = 7;
    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private readonly ILocalizationService _localizationService;
    private readonly IAdLibAudioOutput _audio;
    private readonly AdLibSynth _synth = new();
    private bool _audioRunning;
    private bool _loading;
    private bool _disposed;

    public AdLibTesterViewModel(ILocalizationService localizationService, IAdLibAudioOutput audio)
    {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        Modulator.PropertyChanged += (_, _) => Apply();
        Carrier.PropertyChanged += (_, _) => Apply();
        foreach (var preset in AdLibSynth.Presets) Presets.Add(preset.Name);
        for (var voice = 0; voice < AdLibSynth.Voices; voice++) Voices.Add(new AdLibVoiceItem());
        SelectedPreset = Presets[0];
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public override string Title => _localizationService.GetString("Nav_AdLibTester");

    public ILocalizationService Loc => _localizationService;

    public AdLibOperatorViewModel Modulator { get; } = new();

    public AdLibOperatorViewModel Carrier { get; } = new();

    public ObservableCollection<string> Presets { get; } = [];

    public ObservableCollection<AdLibVoiceItem> Voices { get; } = [];

    public IReadOnlyList<int> Waveforms { get; } = [0, 1, 2, 3];

    [ObservableProperty] public partial string SelectedPreset { get; set; } = "";
    [ObservableProperty] public partial int Feedback { get; set; }
    [ObservableProperty] public partial bool Additive { get; set; }
    [ObservableProperty] public partial int Octave { get; set; } = 4;
    [ObservableProperty] public partial double Volume { get; set; } = 1;
    [ObservableProperty] public partial string? AudioError { get; set; }

    /// <summary>Nuta MIDI klawisza „C” najniższego rzędu przy bieżącej oktawie.</summary>
    public int BaseNote => (Octave + 1) * 12;

    partial void OnSelectedPresetChanged(string value)
    {
        var index = Presets.IndexOf(value);
        if (index < 0) return;
        var patch = AdLibSynth.Presets[index].Patch;
        _loading = true;
        Modulator.Load(patch.Modulator);
        Carrier.Load(patch.Carrier);
        Feedback = patch.Feedback;
        Additive = patch.Additive;
        _loading = false;
        Apply();
    }

    partial void OnFeedbackChanged(int value) => Apply();
    partial void OnAdditiveChanged(bool value) => Apply();
    partial void OnOctaveChanged(int value) => OnPropertyChanged(nameof(BaseNote));
    partial void OnVolumeChanged(double value) => _synth.Volume = value;

    private void Apply()
    {
        if (!_loading) _synth.SetPatch(new AdLibPatch(Modulator.ToOperator(), Carrier.ToOperator(), Feedback, Additive));
    }

    [RelayCommand]
    private void PianoNoteOn(int semitone) => NoteOn(BaseNote + semitone);

    [RelayCommand]
    private void PianoNoteOff(int semitone) => NoteOff(BaseNote + semitone);

    public AdLibTesterState GetState() => new(
        Presets.ToArray(),
        SelectedPreset,
        Modulator.ToSnapshot(),
        Carrier.ToSnapshot(),
        Feedback,
        Additive,
        Octave,
        BaseNote,
        Volume,
        Enumerable.Range(0, AdLibSynth.Voices)
            .Select(voice => _synth.VoiceNote(voice) is var note && note >= 0
                ? new AdLibVoiceSnapshot(voice, note, NoteName(note))
                : new AdLibVoiceSnapshot(voice, null, null))
            .ToArray(),
        AudioError);

    public bool SelectPreset(string name)
    {
        var match = Presets.FirstOrDefault(preset => string.Equals(preset, name, StringComparison.OrdinalIgnoreCase));
        if (match is null) return false;
        SelectedPreset = match;
        return true;
    }

    public void SetOperatorParameter(AdLibOperatorRole role, AdLibOperatorParameter parameter, int value)
    {
        var max = MaxValue(parameter);
        if (value < 0 || value > max) throw new ArgumentOutOfRangeException(nameof(value), value, $"{parameter} must be 0-{max}.");
        var op = role == AdLibOperatorRole.Modulator ? Modulator : Carrier;
        switch (parameter)
        {
            case AdLibOperatorParameter.Multiplier: op.Multiplier = value; break;
            case AdLibOperatorParameter.Ksl: op.Ksl = value; break;
            case AdLibOperatorParameter.TotalLevel: op.TotalLevel = value; break;
            case AdLibOperatorParameter.Attack: op.Attack = value; break;
            case AdLibOperatorParameter.Decay: op.Decay = value; break;
            case AdLibOperatorParameter.SustainLevel: op.SustainLevel = value; break;
            case AdLibOperatorParameter.Release: op.Release = value; break;
            case AdLibOperatorParameter.Waveform: op.Waveform = value; break;
            case AdLibOperatorParameter.Tremolo: op.Tremolo = value != 0; break;
            case AdLibOperatorParameter.Vibrato: op.Vibrato = value != 0; break;
            case AdLibOperatorParameter.Sustained: op.Sustained = value != 0; break;
            case AdLibOperatorParameter.Ksr: op.Ksr = value != 0; break;
            default: throw new ArgumentOutOfRangeException(nameof(parameter), parameter, null);
        }
    }

    public void SetFeedback(int value)
    {
        if (value < 0 || value > 7) throw new ArgumentOutOfRangeException(nameof(value), value, "Feedback must be 0-7.");
        Feedback = value;
    }

    public void SetAdditive(bool enabled) => Additive = enabled;

    public void SetOctave(int octave)
    {
        if (octave < 1 || octave > MaxOctave) throw new ArgumentOutOfRangeException(nameof(octave), octave, $"Octave must be 1-{MaxOctave}.");
        Octave = octave;
    }

    public void SetVolume(double volume)
    {
        if (volume < 0 || volume > 2) throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be 0-2.");
        Volume = volume;
    }

    public void NoteOn(int midiNote)
    {
        if (midiNote is < 0 or > 127) throw new ArgumentOutOfRangeException(nameof(midiNote), midiNote, "MIDI note must be 0-127.");
        EnsureAudio();
        _synth.NoteOn(midiNote);
        RefreshVoices();
    }

    public void NoteOff(int midiNote)
    {
        _synth.NoteOff(midiNote);
        RefreshVoices();
    }

    public void AllNotesOff()
    {
        _synth.AllNotesOff();
        RefreshVoices();
    }

    public override void OnNavigatedTo() => EnsureAudio();

    public override void OnNavigatedFrom() => StopAudio();

    /// <summary>Nazwa nuty w notacji angielskiej, np. 69 → „A4”.</summary>
    public static string NoteName(int midiNote) =>
        string.Create(CultureInfo.InvariantCulture, $"{NoteNames[midiNote % 12]}{midiNote / 12 - 1}");

    private static int MaxValue(AdLibOperatorParameter parameter) => parameter switch
    {
        AdLibOperatorParameter.Multiplier or AdLibOperatorParameter.Attack or AdLibOperatorParameter.Decay
            or AdLibOperatorParameter.SustainLevel or AdLibOperatorParameter.Release => 15,
        AdLibOperatorParameter.Ksl or AdLibOperatorParameter.Waveform => 3,
        AdLibOperatorParameter.TotalLevel => 63,
        _ => 1,
    };

    private void EnsureAudio()
    {
        if (_audioRunning || _disposed) return;
        _audioRunning = _audio.Start(_synth);
        AudioError = _audioRunning ? null : _localizationService.GetString("AdLib_AudioUnavailable");
    }

    private void StopAudio()
    {
        _synth.AllNotesOff();
        RefreshVoices();
        _audio.Halt();
        _audioRunning = false;
    }

    private void RefreshVoices()
    {
        for (var voice = 0; voice < Voices.Count; voice++)
        {
            var note = _synth.VoiceNote(voice);
            Voices[voice].Label = note < 0
                ? string.Create(CultureInfo.InvariantCulture, $"{voice + 1}: -")
                : string.Create(CultureInfo.InvariantCulture, $"{voice + 1}: {NoteName(note)}");
        }
    }

    private void OnLanguageChanged(object? sender, CultureInfo e) => OnPropertyChanged(nameof(Title));

    public void Dispose()
    {
        if (_disposed) return;
        StopAudio();
        _disposed = true;
        _localizationService.LanguageChanged -= OnLanguageChanged;
        _audio.Dispose();
    }
}
