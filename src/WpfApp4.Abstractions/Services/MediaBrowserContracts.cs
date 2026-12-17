using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Services;

/// <summary>One choice of the partition selector: 0 = first FAT volume, 1-4 = an MBR entry of a hard disk image.</summary>
public sealed record MediaBrowserPartition(int Number, string Description);

/// <summary>The sector under the sector map: its state, the file that owns it and its hex dump.</summary>
public sealed record MediaBrowserSector(int Side, int Track, int Sector, string State, string? Owner, string? Note, string Hex);

/// <summary>What the media browser shows; the same data the MCP tool <c>media_browser</c> returns.</summary>
public sealed record MediaBrowserState(
    bool IsOpen,
    string? FileName,
    string? Format,
    string? System,
    string? Kind,
    string Status,
    int Partition,
    IReadOnlyList<MediaBrowserPartition> Partitions,
    int EntryCount,
    IReadOnlyList<MediaEntry> Entries,
    int SelectedEntryIndex,
    int SegmentCount,
    MediaBrowserSector? Sector,
    IReadOnlyList<string> SupportedExtensions);

/// <summary>
/// Drives the media browser from outside: the window and the MCP tool use the same operations. Errors come back as
/// <c>false</c> and as <see cref="MediaBrowserState.Status"/>.
/// </summary>
public interface IMediaBrowserController
{
    /// <param name="limit">Most entries to return.</param>
    MediaBrowserState GetState(int limit = 200);

    /// <summary>Opens an image from a file; <paramref name="partition"/> is 0 (first FAT volume) or the MBR entry 1-4 of a hard disk.</summary>
    bool OpenFile(string path, int partition = 0);

    /// <summary>Chooses another partition of the open hard disk image.</summary>
    bool SelectPartition(int partition);

    /// <summary>Selects the entry with this <see cref="MediaEntry.Index"/>.</summary>
    bool SelectEntry(int index);

    /// <summary>Selects the tape timeline segment with this number.</summary>
    bool SelectSegment(int index);

    /// <summary>Selects a disk sector (numbering from 0, as on the sector map).</summary>
    bool SelectSector(int side, int track, int sector);

    /// <summary>Writes the selected entry to a file on the host.</summary>
    bool ExtractSelected(string path);

    /// <summary>Puts the selected PRG on drive 8 of a C64 and, when <paramref name="run"/>, types LOAD and RUN.</summary>
    bool MountProgram(bool run);

    /// <summary>Reads preview text/metadata for the selected entry (or null when none is selected).</summary>
    MediaPreview? ReadSelectedPreview();

    /// <summary>Creates and opens a new formatted image at <paramref name="path"/> (e.g. ProDOS .hdv/.po).</summary>
    bool CreateImage(string path, string? volumeName = null, int blocks = 0);

    /// <summary>Writes or overwrites a file in the open writable image and saves it back to disk.</summary>
    bool WriteFile(string name, byte[] data, string? fileType = null);

    /// <summary>Deletes a file from the open writable image and saves it back to disk.</summary>
    bool DeleteFile(string name);
}
