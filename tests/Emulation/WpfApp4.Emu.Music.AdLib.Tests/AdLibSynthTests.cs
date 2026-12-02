using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Music.AdLib.Tests;

public sealed class AdLibSynthTests
{
    // YM3812 datasheet: A4 (440 Hz) at block 4 is F-number 0x244 (580) with the 49716 Hz chip sample rate.
    [Fact]
    public void Frequency_A4_MatchesDatasheetBlockAndFnum()
    {
        Assert.Equal((580, 4), AdLibSynth.Frequency(69));
    }

    [Fact]
    public void Frequency_EveryMidiNote_FitsTenBitFnumAndThreeBitBlock()
    {
        for (var note = 0; note < 128; note++)
        {
            var (fnum, block) = AdLibSynth.Frequency(note);
            Assert.InRange(fnum, 0, 1023);
            Assert.InRange(block, 0, 7);
        }
    }

    [Fact]
    public void VoiceNote_FollowsNoteOnAndNoteOff()
    {
        var synth = new AdLibSynth();
        Assert.Equal(-1, synth.VoiceNote(0));

        synth.NoteOn(60);
        Assert.Contains(60, Enumerable.Range(0, AdLibSynth.Voices).Select(synth.VoiceNote));

        synth.NoteOff(60);
        Assert.All(Enumerable.Range(0, AdLibSynth.Voices), voice => Assert.NotEqual(60, synth.VoiceNote(voice)));
    }

    [Fact]
    public void Presets_HaveUniqueNames()
    {
        var names = AdLibSynth.Presets.Select(p => p.Name).ToArray();
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }
}
