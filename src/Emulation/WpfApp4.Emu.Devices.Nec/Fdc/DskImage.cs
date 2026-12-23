using System.Buffers.Binary;
using System.Text;

namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>
/// Obraz dyskietki CPC (standard „MV - CPC” i „EXTENDED CPC DSK”): ścieżki z listą sektorów o własnych ID (C, H, R, N)
/// i bajtach stanu FDC (ST1/ST2). Port z personal-004 <c>CpcDskDiskImage</c>; poprawki: sektory szukane po pełnym ID,
/// rozmiar sektora w standardowym DSK z nagłówka ścieżki, znacznik zmiany i <see cref="Changed"/> do zapisu na dysk.
/// </summary>
public sealed class DskImage
{
    private const int HeaderSize = 0x100;
    private const string StandardSignature = "MV - CPC", ExtendedSignature = "EXTENDED CPC DSK";
    private readonly Dictionary<(int Cylinder, int Head), DskTrack> _tracks = [];

    private DskImage(int trackCount, int headCount, bool extended, bool writable)
    {
        TrackCount = trackCount; HeadCount = headCount; Extended = extended; IsWritable = writable;
    }

    public int TrackCount { get; }
    public int HeadCount { get; }
    public bool Extended { get; }
    public bool IsWritable { get; private set; }

    /// <summary>Changes write protection without replacing the mounted tracks.</summary>
    public void SetWritable(bool writable) => IsWritable = writable;
    public bool Modified { get; private set; }

    /// <summary>Wywoływane po każdym zapisie/formatowaniu (wątek emulacji) – np. zapis pliku na dysk.</summary>
    public Action? Changed { get; set; }

    public static bool IsDsk(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize && (Ascii(data, StandardSignature) || Ascii(data, ExtendedSignature));

    public static DskImage Load(ReadOnlySpan<byte> data, bool writable)
    {
        if (!IsDsk(data)) throw new InvalidDataException("To nie jest obraz DSK CPC (brak nagłówka „MV - CPC” / „EXTENDED CPC DSK”).");
        var extended = Ascii(data, ExtendedSignature);
        var image = new DskImage(data[0x30], data[0x31], extended, writable);
        if (image.TrackCount == 0 || image.HeadCount is < 1 or > 2) throw new InvalidDataException("DSK: zła geometria w nagłówku.");
        var offset = HeaderSize;
        for (var cylinder = 0; cylinder < image.TrackCount; cylinder++)
            for (var head = 0; head < image.HeadCount; head++)
            {
                var length = extended ? data[0x34 + cylinder * image.HeadCount + head] * 0x100 : BinaryPrimitives.ReadUInt16LittleEndian(data[0x32..]);
                if (length == 0) continue; // extended: ścieżka niesformatowana
                if (offset + length > data.Length) throw new InvalidDataException($"DSK: ścieżka {cylinder}/{head} wychodzi poza plik.");
                var track = ParseTrack(data.Slice(offset, length), extended);
                image._tracks[(cylinder, head)] = track;
                offset += length;
            }
        return image;
    }

    /// <summary>Ścieżka pod głowicą (fizyczny cylinder i strona); null = niesformatowana albo poza obrazem.</summary>
    public DskTrack? Track(int cylinder, int head) => _tracks.GetValueOrDefault((cylinder, head));

    /// <summary>Formatuje ścieżkę: nowe ID sektorów, dane wypełnione bajtem <paramref name="filler"/>.</summary>
    public void FormatTrack(int cylinder, int head, IReadOnlyList<(byte C, byte H, byte R, byte N)> ids, byte filler)
    {
        var track = new DskTrack();
        foreach (var id in ids)
            track.Sectors.Add(new DskSector(id.C, id.H, id.R, id.N, 0, 0, Enumerable.Repeat(filler, 128 << Math.Min((int)id.N, 6)).ToArray()));
        _tracks[(cylinder, head)] = track;
        MarkChanged();
    }

    internal void MarkChanged()
    {
        Modified = true;
        Changed?.Invoke();
    }

    /// <summary>Zapis do pliku: standardowy DSK, gdy wczytany jako standardowy i wszystkie ścieżki są równej długości; inaczej extended.</summary>
    public byte[] Save()
    {
        var tracks = new byte[TrackCount * HeadCount][];
        for (var cylinder = 0; cylinder < TrackCount; cylinder++)
            for (var head = 0; head < HeadCount; head++)
                tracks[cylinder * HeadCount + head] = Track(cylinder, head) is { } track ? BuildTrack(track, cylinder, head) : [];
        var standard = !Extended && tracks.All(t => t.Length == tracks[0].Length && t.Length > 0)
            && _tracks.Values.All(t => t.Sectors.All(s => s.Data.Length == 128 << s.N && s.N == t.Sectors[0].N));
        var image = new byte[HeaderSize + tracks.Sum(t => t.Length)];
        Encoding.ASCII.GetBytes(standard ? "MV - CPCEMU Disk-File\r\nDisk-Info\r\n" : "EXTENDED CPC DSK File\r\nDisk-Info\r\n").CopyTo(image, 0);
        Encoding.ASCII.GetBytes("WpfApp").CopyTo(image, 0x22);
        image[0x30] = (byte)TrackCount;
        image[0x31] = (byte)HeadCount;
        if (standard) BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x32), (ushort)tracks[0].Length);
        var offset = HeaderSize;
        for (var i = 0; i < tracks.Length; i++)
        {
            if (!standard) image[0x34 + i] = (byte)(tracks[i].Length / 0x100);
            tracks[i].CopyTo(image, offset);
            offset += tracks[i].Length;
        }
        return image;
    }

    private static DskTrack ParseTrack(ReadOnlySpan<byte> data, bool extended)
    {
        if (data.Length < HeaderSize || !Ascii(data, "Track-Info")) throw new InvalidDataException("DSK: zły nagłówek ścieżki.");
        var track = new DskTrack { Gap3 = data[0x16], Filler = data[0x17] };
        var dataOffset = HeaderSize;
        for (var i = 0; i < data[0x15]; i++)
        {
            var d = data.Slice(0x18 + i * 8, 8);
            // Standard: rozmiar z nagłówka ścieżki; extended: rzeczywista długość danych (może obejmować kilka kopii „słabego” sektora).
            var length = extended ? BinaryPrimitives.ReadUInt16LittleEndian(d[6..]) : 128 << Math.Min((int)data[0x14], 6);
            if (dataOffset + length > data.Length) throw new InvalidDataException("DSK: sektor wychodzi poza ścieżkę.");
            track.Sectors.Add(new DskSector(d[0], d[1], d[2], d[3], d[4], d[5], data.Slice(dataOffset, length).ToArray()));
            dataOffset += length;
        }
        return track;
    }

    private static byte[] BuildTrack(DskTrack track, int cylinder, int head)
    {
        var dataLength = track.Sectors.Sum(s => s.Data.Length);
        var data = new byte[(HeaderSize + dataLength + 0xFF) & ~0xFF];
        Encoding.ASCII.GetBytes("Track-Info\r\n").CopyTo(data, 0);
        data[0x10] = (byte)cylinder;
        data[0x11] = (byte)head;
        data[0x14] = track.Sectors.Count > 0 ? track.Sectors[0].N : (byte)2;
        data[0x15] = (byte)track.Sectors.Count;
        data[0x16] = track.Gap3;
        data[0x17] = track.Filler;
        var offset = HeaderSize;
        for (var i = 0; i < track.Sectors.Count; i++)
        {
            var s = track.Sectors[i];
            var d = data.AsSpan(0x18 + i * 8, 8);
            d[0] = s.C; d[1] = s.H; d[2] = s.R; d[3] = s.N; d[4] = s.Status1; d[5] = s.Status2;
            BinaryPrimitives.WriteUInt16LittleEndian(d[6..], (ushort)s.Data.Length);
            s.Data.CopyTo(data, offset);
            offset += s.Data.Length;
        }
        return data;
    }

    private static bool Ascii(ReadOnlySpan<byte> data, string value) =>
        data.Length >= value.Length && Encoding.ASCII.GetString(data[..value.Length]) == value;
}

public sealed class DskTrack
{
    public List<DskSector> Sectors { get; } = [];
    public byte Gap3 { get; init; } = 0x4E;
    public byte Filler { get; init; } = 0xE5;
}

/// <summary>Sektor: ID z pola adresowego (C, H, R, N), ST1/ST2 zapisane przez narzędzie zrzucające, dane (długość może różnić się od 128·2^N).</summary>
public sealed record DskSector(byte C, byte H, byte R, byte N, byte Status1, byte Status2, byte[] Data);
