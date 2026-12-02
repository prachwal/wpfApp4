namespace WpfApp4.Emu.Music.Contracts;

/// <summary>
/// Extensible registry of <see cref="IMusicFormat"/> implementations (SID, AY, AdLib, Trackers, ...).
/// Adding a new music chip or format is as simple as registering another <see cref="IMusicFormat"/> in DI.
/// </summary>
public sealed class MusicFormatRegistry
{
    public MusicFormatRegistry(IEnumerable<IMusicFormat> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        Formats = [.. formats];
    }

    public IReadOnlyList<IMusicFormat> Formats { get; }

    public IReadOnlyList<string> AllExtensions =>
        [.. Formats.SelectMany(f => f.Extensions).Distinct(StringComparer.OrdinalIgnoreCase)];

    public IMusicFormat? FindFormat(ReadOnlySpan<byte> data, string fileName)
    {
        foreach (IMusicFormat format in Formats)
        {
            try
            {
                if (format.Probe(data, fileName))
                {
                    return format;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Probe nie powinien rzucać; wadliwy format nie może zablokować wyboru pozostałych.
                continue;
            }
        }

        return null;
    }

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        IMusicFormat format = FindFormat(data, fileName)
            ?? throw new MusicFormatException($"Nieobsługiwany format pliku muzycznego: '{fileName}'.")
            {
                Extension = System.IO.Path.GetExtension(fileName).ToLowerInvariant(),
            };
        return format.Load(data, fileName);
    }
}
