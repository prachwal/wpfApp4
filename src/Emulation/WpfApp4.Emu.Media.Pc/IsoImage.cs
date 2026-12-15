using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Pc;

/// <summary>
/// A CD image file, read only: a plain <c>.iso</c> (2048 bytes per block, ECMA-119 / ISO 9660 data track) or a raw <c>.bin</c> of 2352-byte sectors
/// of one data track. Raw layout (ECMA-130, "Yellow Book"): 12-byte sync 00 FF*10 00, 4-byte header (minute, second, frame, mode), then
/// MODE 1: 2048 bytes of user data at offset 16; MODE 2 form 1 (CD-ROM XA): 8-byte sub-header and the 2048 bytes at offset 24.
/// A raw sector of MODE 2 form 2 (2324 bytes of user data) is not a 2048-byte block and is not supported.
/// The file is read from disk on demand (no copy in memory) and opened for reading only.
/// </summary>
public sealed class IsoImage : IIdentifiedOpticalImage
{
    public const int SectorSize = IOpticalImage.SectorSize;
    public const int RawSectorSize = 2352;

    private readonly FileStream _stream;
    private readonly int _stride;
    private readonly int _offset;

    private IsoImage(FileStream stream, int stride, int offset)
    {
        _stream = stream;
        _stride = stride;
        _offset = offset;
        TotalSectors = stream.Length / stride;
    }

    public long TotalSectors { get; }

    /// <summary>True when the image is a raw 2352-byte track (<c>.bin</c>).</summary>
    public bool IsRaw => _stride == RawSectorSize;

    public string GetContentIdentity()
    {
        lock (_stream)
        {
            long position = _stream.Position;
            try
            {
                _stream.Position = 0;
                return Convert.ToHexString(SHA256.HashData(_stream));
            }
            finally { _stream.Position = position; }
        }
    }

    /// <exception cref="InvalidDataException">Shorter than one sector, or a raw track in an unsupported mode.</exception>
    public static IsoImage Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            if (stream.Length < SectorSize) throw new InvalidDataException($"CD image ({stream.Length} B) is shorter than one 2048-byte sector.");
            Span<byte> head = stackalloc byte[16];
            var read = stream.Read(head);
            if (read == 16 && IsSync(head) && stream.Length % RawSectorSize == 0)
            {
                var offset = head[15] switch
                {
                    1 => 16,
                    2 => 24,
                    _ => throw new InvalidDataException($"Raw CD sector in mode {head[15]} is not a data sector (need MODE 1 or MODE 2 form 1)."),
                };
                return new IsoImage(stream, RawSectorSize, offset);
            }

            return new IsoImage(stream, SectorSize, 0);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public void ReadSector(long lba, Span<byte> destination)
    {
        if ((ulong)lba >= (ulong)TotalSectors)
        {
            destination[..SectorSize].Clear();
            return;
        }

        lock (_stream)
        {
            _stream.Position = (lba * _stride) + _offset;
            _stream.ReadExactly(destination[..SectorSize]);
        }
    }

    public void Dispose() => _stream.Dispose();

    private static bool IsSync(ReadOnlySpan<byte> head)
    {
        if (head[0] != 0 || head[11] != 0) return false;
        for (var i = 1; i <= 10; i++) if (head[i] != 0xFF) return false;
        return true;
    }
}
