using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the Apple I Signetics 2513 character ROM (<c>roms/apple1/apple1-2513.bin</c>, 1024 B = 128×8 B),
/// mirrors bits 1..5 into 7×8 cells (MSB-left), and folds lowercase ASCII to uppercase as on real Apple I hardware.
/// </summary>
public sealed class Apple1RomFontSource(string? romsDirectoryOverride = null) : GlyphFontSourceBase(romsDirectoryOverride)
{
    public const int ExpectedByteLength = 1024;

    protected override bool IsExternalRom => true;

    public override string Id => "apple1-2513-7x8";

    public override string Name => "Apple I Signetics 2513 7×8 (.bin)";

    public override string SourceFormat => "Signetics 2513 ROM (1024 B, mirrored 7×8 uppercase)";

    public override string AssetFileName => Path.Combine("apple1", "apple1-2513.bin");

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes) =>
        Apple1CharacterRom.Parse(rawBytes, Id, Name, SourceFormat);
}
