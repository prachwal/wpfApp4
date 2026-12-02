using System.ComponentModel;
using System.Globalization;
using WpfApp4.Emu.Music.AdLib;
using WpfApp4.Modules.Music.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Music.Tests;

public sealed class AdLibTesterViewModelTests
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

    private sealed class FakeAudioOutput(bool available = true) : IAdLibAudioOutput
    {
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public bool IsRunning { get; private set; }

        public bool Start(AdLibSynth synth)
        {
            StartCalls++;
            IsRunning = available;
            return available;
        }

        public void Halt()
        {
            StopCalls++;
            IsRunning = false;
        }

        public void Dispose() => Halt();
    }

    private static (AdLibTesterViewModel Vm, FakeAudioOutput Audio) Create(bool audioAvailable = true)
    {
        var audio = new FakeAudioOutput(audioAvailable);
        return (new AdLibTesterViewModel(new StubLocalizationService(), audio), audio);
    }

    [Fact]
    public void Constructor_ExposesAllPresetsAndNineVoices_AndLoadsFirstPreset()
    {
        var (vm, _) = Create();

        AdLibTesterState state = vm.GetState();

        Assert.Equal(AdLibSynth.Presets.Count, state.Presets.Count);
        Assert.Equal(AdLibSynth.Presets[0].Name, state.SelectedPreset);
        Assert.Equal(AdLibSynth.Voices, state.Voices.Count);
        Assert.All(state.Voices, voice => Assert.Null(voice.Note));
    }

    [Fact]
    public void SelectPreset_LoadsPatchOperatorValues_IgnoringCase()
    {
        var (vm, _) = Create();

        Assert.True(vm.SelectPreset("flet"));

        AdLibTesterState state = vm.GetState();
        Assert.Equal("Flet", state.SelectedPreset);
        Assert.Equal(40, state.Modulator.TotalLevel);
        Assert.True(state.Carrier.Tremolo);
    }

    [Fact]
    public void SelectPreset_UnknownName_ReturnsFalseAndKeepsSelection()
    {
        var (vm, _) = Create();
        string before = vm.SelectedPreset;

        Assert.False(vm.SelectPreset("no such preset"));

        Assert.Equal(before, vm.SelectedPreset);
    }

    [Fact]
    public void SetOperatorParameter_ChangesOnlyTheChosenOperator()
    {
        var (vm, _) = Create();
        AdLibOperatorSnapshot modulatorBefore = vm.GetState().Modulator;

        vm.SetOperatorParameter(AdLibOperatorRole.Carrier, AdLibOperatorParameter.TotalLevel, 10);
        vm.SetOperatorParameter(AdLibOperatorRole.Carrier, AdLibOperatorParameter.Vibrato, 1);

        AdLibTesterState state = vm.GetState();
        Assert.Equal(10, state.Carrier.TotalLevel);
        Assert.True(state.Carrier.Vibrato);
        Assert.Equal(modulatorBefore, state.Modulator);
    }

    [Theory]
    [InlineData(AdLibOperatorParameter.Multiplier, 16)]
    [InlineData(AdLibOperatorParameter.Ksl, 4)]
    [InlineData(AdLibOperatorParameter.TotalLevel, 64)]
    [InlineData(AdLibOperatorParameter.Waveform, 4)]
    [InlineData(AdLibOperatorParameter.Tremolo, 2)]
    [InlineData(AdLibOperatorParameter.Attack, -1)]
    public void SetOperatorParameter_OutOfRange_Throws(AdLibOperatorParameter parameter, int value)
    {
        var (vm, _) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => vm.SetOperatorParameter(AdLibOperatorRole.Modulator, parameter, value));
    }

    [Fact]
    public void NoteOn_UsesVoiceAndNoteNameAndStartsAudio()
    {
        var (vm, audio) = Create();

        vm.NoteOn(69);

        AdLibTesterState state = vm.GetState();
        AdLibVoiceSnapshot voice = Assert.Single(state.Voices, v => v.Note is not null);
        Assert.Equal(69, voice.Note);
        Assert.Equal("A4", voice.NoteName);
        Assert.Equal(1, audio.StartCalls);
        Assert.Null(state.AudioError);
    }

    [Fact]
    public void NoteOff_FreesTheVoice()
    {
        var (vm, _) = Create();
        vm.NoteOn(60);

        vm.NoteOff(60);

        Assert.All(vm.GetState().Voices, voice => Assert.Null(voice.Note));
    }

    [Fact]
    public void TenthNote_ReusesAVoice_SoNineNotesStayAudible()
    {
        var (vm, _) = Create();

        for (var note = 60; note < 70; note++) vm.NoteOn(note);

        IReadOnlyList<AdLibVoiceSnapshot> voices = vm.GetState().Voices;
        Assert.Equal(AdLibSynth.Voices, voices.Count(v => v.Note is not null));
        Assert.Contains(voices, v => v.Note == 69);
    }

    [Fact]
    public void NoteOn_OutOfMidiRange_Throws()
    {
        var (vm, _) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => vm.NoteOn(128));
    }

    [Fact]
    public void NoteOn_WithoutAudioDevice_ReportsAudioError()
    {
        var (vm, _) = Create(audioAvailable: false);

        vm.NoteOn(60);

        Assert.Equal("AdLib_AudioUnavailable", vm.GetState().AudioError);
    }

    [Fact]
    public void NavigatingAwayStopsAudioAndReleasesVoices()
    {
        var (vm, audio) = Create();
        vm.OnNavigatedTo();
        vm.NoteOn(64);

        vm.OnNavigatedFrom();

        Assert.Equal(1, audio.StopCalls);
        Assert.False(audio.IsRunning);
        Assert.All(vm.GetState().Voices, voice => Assert.Null(voice.Note));
    }

    [Fact]
    public void SetVolumeAndOctaveAndFeedback_AreValidatedAndReported()
    {
        var (vm, _) = Create();

        vm.SetVolume(1.5);
        vm.SetOctave(6);
        vm.SetFeedback(7);
        vm.SetAdditive(true);

        AdLibTesterState state = vm.GetState();
        Assert.Equal(1.5, state.Volume);
        Assert.Equal(6, state.Octave);
        Assert.Equal(84, state.BaseNote);
        Assert.Equal(7, state.Feedback);
        Assert.True(state.Additive);
        Assert.Throws<ArgumentOutOfRangeException>(() => vm.SetOctave(8));
        Assert.Throws<ArgumentOutOfRangeException>(() => vm.SetVolume(2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => vm.SetFeedback(8));
    }

    [Theory]
    [InlineData(0, "C-1")]
    [InlineData(60, "C4")]
    [InlineData(69, "A4")]
    [InlineData(127, "G9")]
    public void NoteName_UsesScientificPitchNotation(int midiNote, string expected)
    {
        Assert.Equal(expected, AdLibTesterViewModel.NoteName(midiNote));
    }
}
