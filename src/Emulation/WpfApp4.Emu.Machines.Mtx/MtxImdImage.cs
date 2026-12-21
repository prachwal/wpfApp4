using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Mtx;

/// <summary>ImageDisk sectors for FDX media with explicit track geometry.</summary>
public sealed class MtxImdImage : IDiskImage
{
    private sealed record Track(byte[] Header, byte[][] Sectors);
    private readonly Dictionary<(int Track, int Side), Track> _tracks = [];
    private readonly byte[] _preamble;

    public MtxImdImage(byte[] image, bool writable)
    {
        ArgumentNullException.ThrowIfNull(image);
        IsWritable = writable;
        int end = Array.IndexOf(image, (byte)0x1a);
        if (!IsImage(image) || end < 4) throw new InvalidDataException("Invalid ImageDisk header.");
        _preamble = image[..(end + 1)];
        int pos = end + 1;
        byte[] Take(int count)
        {
            if (count < 0 || count > image.Length - pos) throw new InvalidDataException("Truncated ImageDisk image.");
            byte[] result = image.AsSpan(pos, count).ToArray();
            pos += count;
            return result;
        }

        while (pos < image.Length)
        {
            byte[] h = Take(5);
            int cylinder = h[1], side = h[2] & 1, count = h[3], sizeCode = h[4];
            if (h[0] > 5 || (h[2] & 0x3e) != 0 || count == 0 || sizeCode > 3)
                throw new InvalidDataException("Unsupported ImageDisk track format.");
            byte[] ids = Take(count);
            if (!ids.Order().SequenceEqual(Enumerable.Range(1, count).Select(i => (byte)i)))
                throw new InvalidDataException("FDX requires contiguous sector IDs starting at 1.");
            byte[] cylinders = (h[2] & 0x80) != 0 ? Take(count) : [];
            byte[] heads = (h[2] & 0x40) != 0 ? Take(count) : [];
            if (cylinders.Any(c => c != cylinder) || heads.Any(s => s != side))
                throw new InvalidDataException("ImageDisk logical and physical track maps differ.");
            byte[] header = [.. h, .. ids, .. cylinders, .. heads];
            byte[][] sectors = new byte[count][];
            int size = 128 << sizeCode;
            foreach (byte id in ids)
            {
                byte type = Take(1)[0];
                byte[] data = type switch
                {
                    1 => Take(size),
                    2 => Enumerable.Repeat(Take(1)[0], size).ToArray(),
                    _ => throw new InvalidDataException("ImageDisk contains missing, deleted or damaged sectors.")
                };
                sectors[id - 1] = data;
            }
            if (!_tracks.TryAdd((cylinder, side), new(header, sectors)))
                throw new InvalidDataException("Duplicate ImageDisk track.");
        }
        if (_tracks.Count == 0) throw new InvalidDataException("ImageDisk has no tracks.");
        Tracks = _tracks.Keys.Max(k => k.Track) + 1;
        Sides = _tracks.Keys.Max(k => k.Side) + 1;
        for (int t = 0; t < Tracks; t++)
            for (int s = 0; s < Sides; s++)
                if (!_tracks.ContainsKey((t, s))) throw new InvalidDataException("ImageDisk has missing tracks.");
    }

    public static bool IsImage(ReadOnlySpan<byte> data) => data.StartsWith("IMD "u8);
    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack => _tracks[(0, 0)].Sectors.Length;
    public int SectorSize => _tracks[(0, 0)].Sectors[0].Length;
    public bool IsWritable { get; }
    public int GetSectorCount(int track, int side) => _tracks[(track, side)].Sectors.Length;
    public int GetSectorSize(int track, int side, int sector) => _tracks[(track, side)].Sectors[sector - 1].Length;
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _tracks[(track, side)].Sectors[sector - 1];
    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Disk is read-only.");
        byte[] target = _tracks[(track, side)].Sectors[sector - 1];
        if (data.Length != target.Length) throw new ArgumentException("Invalid sector size.", nameof(data));
        data.CopyTo(target);
    }

    public byte[] ToArray()
    {
        using MemoryStream output = new();
        output.Write(_preamble);
        foreach (var track in _tracks.OrderBy(t => t.Key.Track).ThenBy(t => t.Key.Side).Select(t => t.Value))
        {
            output.Write(track.Header);
            foreach (byte id in track.Header.AsSpan(5, track.Sectors.Length))
            {
                byte[] sector = track.Sectors[id - 1];
                if (sector.AsSpan().IndexOfAnyExcept(sector[0]) < 0)
                {
                    output.WriteByte(2);
                    output.WriteByte(sector[0]);
                }
                else
                {
                    output.WriteByte(1);
                    output.Write(sector);
                }
            }
        }
        return output.ToArray();
    }
}
