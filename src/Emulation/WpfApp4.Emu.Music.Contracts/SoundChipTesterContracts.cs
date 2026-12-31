namespace WpfApp4.Emu.Music.Contracts;

/// <summary>One editable parameter exposed by a standalone sound-chip tester.</summary>
public sealed record SoundChipParameter(
    string Key,
    string Label,
    string Group,
    double Min,
    double Max,
    double Step,
    double Value,
    bool IsToggle = false);

/// <summary>
/// Generic contract for a standalone sound-chip synthesizer/tester (AdLib OPL2, SID, AY-3-8910, POKEY, Paula, etc.).
/// Implementations live in <c>WpfApp4.Emu.Music.*</c> assemblies and are auto-discovered by <c>MusicModule</c>.
/// </summary>
public interface ISoundChipTester
{
    string Id { get; }
    string Name { get; }
    string Chip { get; }
    IReadOnlyList<string> Presets { get; }
    IReadOnlyList<SoundChipParameter> GetParameters();
    bool SetParameter(string key, double value);
    bool ApplyPreset(string name);
    void NoteOn(int midiNote);
    void NoteOff(int midiNote);
    void AllNotesOff();
    void Render(Span<float> destination, int sampleRate);
}

/// <summary>Registry of discovered <see cref="ISoundChipTester"/> implementations, deduplicated by <see cref="ISoundChipTester.Id"/>.</summary>
public sealed class SoundChipTesterRegistry(IEnumerable<ISoundChipTester> testers)
{
    public IReadOnlyList<ISoundChipTester> Testers { get; } =
        [.. testers.DistinctBy(static t => t.Id, StringComparer.OrdinalIgnoreCase)];
}
