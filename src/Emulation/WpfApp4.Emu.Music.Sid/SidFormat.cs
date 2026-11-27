using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Sid;

/// <summary>Pliki PSID (v1–v4) i RSID z kolekcji HVSC: muzyka C64 jako program 6502 odtwarzany w mini-C64 z układem SID.</summary>
public sealed class SidFormat : IMusicFormat
{
    public string Name => "PSID/RSID";

    public MusicChip Chip => MusicChip.Sid;

    public IReadOnlyList<string> Extensions { get; } = [".sid"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) => PsidHeader.HasMagic(data);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        var header = PsidHeader.Parse(data);
        return new SidPlayer(header, $"{(header.IsRsid ? "RSID" : "PSID")} v{header.Version}");
    }
}
