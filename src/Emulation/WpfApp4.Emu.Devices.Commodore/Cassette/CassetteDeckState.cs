namespace WpfApp4.Emu.Devices.Cassette;

public sealed record CassetteDeckState(
    long ClockHz, string? Path, string? MediaSha256, bool Writable, bool IsTap,
    CassetteMode Mode, double Position, double Length, bool Moving, bool? LastInput,
    byte[]? Recording, long RecordIndex, bool Dirty, int[]? TapRecording, long TapRecordCycles,
    int TapIndex, long TapCyclesUntilEdge, bool TapLevel, bool TapWriteLevel,
    int WarpMultiplier, int TapPlaybackSpeedMultiplier);
