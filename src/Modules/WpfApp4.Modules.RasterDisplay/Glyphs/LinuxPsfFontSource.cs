using System.Buffers.Binary;
using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Loads the Linux Console PC Screen Font (<c>linux_vga_8x16.psf</c>), parsing PSF1 (0x0436)
/// or PSF2 (0x864AB572) binary headers and extracting the unified 256-glyph bitmap table.
/// </summary>
public sealed class LinuxPsfFontSource(string? fontsDirectoryOverride = null) : GlyphFontSourceBase(fontsDirectoryOverride)
{
    private const ushort Psf1Magic = 0x0436;
    private const uint Psf2Magic = 0x864AB572u;

    public override string Id => "linux-psf-8x16";

    public override string Name => "Linux Console VGA 8×16 (.PSF)";

    public override string SourceFormat => "PC Screen Font (PSF1/PSF2 header + bitmap)";

    public override string AssetFileName => "linux_vga_8x16.psf";

    public override RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length >= 4 && BinaryPrimitives.ReadUInt16LittleEndian(rawBytes) == Psf1Magic)
        {
            byte mode = rawBytes[2];
            int charHeight = rawBytes[3];
            int glyphCount = (mode & 0x01) != 0 ? 512 : 256;
            int headerSize = 4;

            return ExtractUnified(rawBytes, headerSize, glyphWidth: 8, charHeight, glyphCount);
        }

        if (rawBytes.Length >= 32 && BinaryPrimitives.ReadUInt32LittleEndian(rawBytes) == Psf2Magic)
        {
            int headerSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.Slice(8, 4));
            int glyphCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.Slice(16, 4));
            int glyphHeight = (int)BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.Slice(24, 4));
            int glyphWidth = (int)BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.Slice(28, 4));

            return ExtractUnified(rawBytes, headerSize, glyphWidth, glyphHeight, glyphCount);
        }

        throw new InvalidDataException("Unrecognized PSF binary header (expected PSF1 0x0436 or PSF2 0x864AB572).");
    }

    private RasterGlyphFont ExtractUnified(
        ReadOnlySpan<byte> rawBytes,
        int headerSize,
        int glyphWidth,
        int glyphHeight,
        int sourceGlyphCount)
    {
        int bytesPerRow = (glyphWidth + 7) >> 3;
        int bytesPerGlyph = bytesPerRow * glyphHeight;
        int copyCount = Math.Min(256, sourceGlyphCount);
        int required = headerSize + copyCount * bytesPerGlyph;

        if (rawBytes.Length < required)
        {
            throw new InvalidDataException($"PSF file is truncated: expected at least {required} bytes, got {rawBytes.Length}.");
        }

        byte[] unified = new byte[256 * bytesPerGlyph];
        rawBytes.Slice(headerSize, copyCount * bytesPerGlyph).CopyTo(unified);

        return new RasterGlyphFont(Id, Name, SourceFormat, AssetFileName, glyphWidth, glyphHeight, glyphCount: 256, unified);
    }
}
