using System.IO;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.RasterDisplay.Glyphs;

/// <summary>
/// Base class for per-file binary glyph font loaders. Resolves the file in the local, git-ignored
/// <c>roms/</c> folder and delegates format-specific decoding to subclasses.
/// </summary>
public abstract class GlyphFontSourceBase : IGlyphFontSource
{
    private readonly string? _fontsDirectoryOverride;

    protected GlyphFontSourceBase(string? fontsDirectoryOverride = null)
    {
        _fontsDirectoryOverride = fontsDirectoryOverride;
    }

    public abstract string Id { get; }

    public abstract string Name { get; }

    public abstract string SourceFormat { get; }

    public abstract string AssetFileName { get; }

    public RasterGlyphFont Load()
    {
        string path = ResolveAssetPath();
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Binary glyph font asset '{AssetFileName}' was not found at '{path}'.", path);
        }

        byte[] raw = File.ReadAllBytes(path);
        return Parse(raw);
    }

    public abstract RasterGlyphFont Parse(ReadOnlySpan<byte> rawBytes);

    protected virtual bool IsExternalRom => false;

    protected string ResolveAssetPath()
    {
        if (!string.IsNullOrWhiteSpace(_fontsDirectoryOverride))
        {
            return Path.Combine(_fontsDirectoryOverride, AssetFileName);
        }

        string assemblyDir = Path.GetDirectoryName(typeof(GlyphFontSourceBase).Assembly.Location)
            ?? AppContext.BaseDirectory;

        // No font or ROM file is part of the repository: everything comes from the ignored roms/ folder.
        string relativePath = Path.Combine("roms", IsExternalRom ? string.Empty : "fonts", AssetFileName);
        foreach (string startDir in new[] { AppContext.BaseDirectory, assemblyDir, Environment.CurrentDirectory })
        {
            string? found = FindInParentDirectories(startDir, relativePath);
            if (found is not null)
            {
                return found;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, relativePath);
    }

    private static string? FindInParentDirectories(string startDirectory, string relativePath)
    {
        DirectoryInfo? dir = new(startDirectory);
        for (int depth = 0; depth < 8 && dir is not null; depth++)
        {
            string candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
