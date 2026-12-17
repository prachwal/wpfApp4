using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Apple2;

/// <summary>Apple II / IIe ProDOS block volume format (.hdv, .po) with read/write/create support.</summary>
public sealed class ProDosMediaFormat : ICreatableMediaFormat
{
    public const int BlockSize = 512;
    public const int MaxBlocks = 65_535;
    private const int VolumeDirBlock = 2;
    private const int EntryLength = 0x27;
    private const int EntriesPerBlock = 13;

    public string Id => "prodos";
    public string Name => "Apple ProDOS";
    public string System => "Apple II / IIe";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".hdv", ".po"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        string ext = Path.GetExtension(fileName);
        if (!ext.Equals(".hdv", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".po", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (data.Length == 0 || data.Length % BlockSize != 0 || data.Length / BlockSize > MaxBlocks)
            return 0;
        if (data.Length >= 3 * BlockSize)
        {
            int b2 = VolumeDirBlock * BlockSize;
            if ((data[b2 + 4] & 0xF0) == 0xF0 && data[b2 + 0x23] == EntryLength && data[b2 + 0x24] == EntriesPerBlock)
                return 95;
        }
        return 55;
    }

    public byte[] CreateImage(string volumeName, int blocks = 0)
    {
        int totalBlocks = blocks <= 0 ? 32_768 : Math.Clamp(blocks, 16, MaxBlocks);
        string cleanName = NormalizeProDosName(string.IsNullOrWhiteSpace(volumeName) ? "APPLE2E" : volumeName);
        byte[] data = new byte[totalBlocks * BlockSize];

        int b2 = VolumeDirBlock * BlockSize;
        data[b2 + 4] = (byte)(0xF0 | cleanName.Length);
        Encoding.ASCII.GetBytes(cleanName).CopyTo(data, b2 + 5);
        data[b2 + 0x22] = 0x01;
        data[b2 + 0x23] = EntryLength;
        data[b2 + 0x24] = EntriesPerBlock;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(b2 + 0x25, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(b2 + 0x27, 2), 6);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(b2 + 0x29, 2), (ushort)totalBlocks);

        int bitmapBlocks = (totalBlocks + 4095) / 4096;
        for (int b = 0; b < bitmapBlocks; b++)
            Array.Fill(data, (byte)0xFF, (6 + b) * BlockSize, BlockSize);
        for (int blk = 0; blk < 6 + bitmapBlocks; blk++)
            SetBlockUsed(data, 6, blk, used: true);

        return data;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0 || data.Length % BlockSize != 0 || data.Length / BlockSize > MaxBlocks)
            throw new InvalidDataException("Obraz ProDOS musi być wielokrotnością 512 bajtów (maks. 65 535 bloków).");
        return new ProDosMediaImage(Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant(), data.ToArray());
    }

    internal static string NormalizeProDosName(string name)
    {
        var sb = new StringBuilder(15);
        foreach (char ch in name.ToUpperInvariant())
        {
            if (sb.Length == 0 && !(ch is >= 'A' and <= 'Z')) continue;
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9' or '.') sb.Append(ch);
            if (sb.Length == 15) break;
        }
        return sb.Length > 0 ? sb.ToString() : "FILE";
    }

    internal static void SetBlockUsed(byte[] data, int bitmapStartBlock, int block, bool used)
    {
        int byteOffset = bitmapStartBlock * BlockSize + (block >> 3);
        if ((uint)byteOffset >= (uint)data.Length) return;
        byte mask = (byte)(0x80 >> (block & 7));
        if (used) data[byteOffset] &= (byte)~mask;
        else data[byteOffset] |= mask;
    }

    internal static bool IsBlockFree(ReadOnlySpan<byte> data, int bitmapStartBlock, int block)
    {
        int byteOffset = bitmapStartBlock * BlockSize + (block >> 3);
        if ((uint)byteOffset >= (uint)data.Length) return false;
        return (data[byteOffset] & (0x80 >> (block & 7))) != 0;
    }

    private sealed class ProDosMediaImage : IWritableMediaImage, ILbaDiskImage
    {
        private readonly string _formatName;
        private readonly byte[] _data;
        private readonly int _totalBlocks;
        private string _title = string.Empty;
        private int _bitmapBlock = 6;
        private readonly List<ProDosEntry> _parsed = [];
        private readonly List<MediaEntry> _entries = [];
        private readonly Dictionary<int, (int EntryIndex, SectorState State)> _blockOwners = [];

        public ProDosMediaImage(string formatName, byte[] data)
        {
            _formatName = string.IsNullOrEmpty(formatName) ? "HDV" : formatName;
            _data = data;
            _totalBlocks = data.Length / BlockSize;
            Geometry = new DiskGeometryInfo(_totalBlocks, 1, BlockSize, (_, _) => 1);
            Reload();
        }

        public byte[] RawBytes => _data;
        public string FormatName => _formatName;
        public string System => "Apple II / IIe (ProDOS)";
        public string Title => _title;
        public MediaKind Kind => MediaKind.Disk;
        public DiskGeometryInfo? Geometry { get; }
        public IReadOnlyList<TapeSegment> Segments => [];
        public IReadOnlyList<MediaEntry> Entries => _entries;

        public IReadOnlyList<KeyValuePair<string, string>> Properties
        {
            get
            {
                int free = 0;
                for (int b = 0; b < _totalBlocks; b++)
                    if (IsBlockFree(_data, _bitmapBlock, b)) free++;
                return
                [
                    new("Wolumin", string.IsNullOrEmpty(_title) ? "(niesformatowany)" : "/" + _title),
                    new("Bloki", $"{_totalBlocks} ({_totalBlocks * BlockSize / 1024} KiB)"),
                    new("Wolne bloki", $"{free} ({free * BlockSize / 1024} KiB)"),
                    new("Pliki", _entries.Count.ToString(CultureInfo.InvariantCulture)),
                ];
            }
        }

        public long StartLba => 0;
        public long ToLba(int side, int track, int sector) => track;
        public (int Side, int Track, int Sector)? FromLba(long lba) =>
            lba >= 0 && lba < _totalBlocks ? (0, (int)lba, 0) : null;

        public SectorInfo GetSector(int side, int track, int sector)
        {
            if (track < 0 || track >= _totalBlocks) return new(SectorState.Unknown);
            if (_blockOwners.TryGetValue(track, out var owner)) return new(owner.State, owner.EntryIndex);
            return IsBlockFree(_data, _bitmapBlock, track) ? new(SectorState.Free) : new(SectorState.System);
        }

        public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) =>
            _parsed.FirstOrDefault(e => e.Entry.Index == entry.Index) is { } parsed
                ? [.. parsed.Blocks.Select(b => (0, b, 0))]
                : [];

        public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) =>
            track >= 0 && track < _totalBlocks
                ? _data.AsMemory(track * BlockSize, BlockSize)
                : ReadOnlyMemory<byte>.Empty;

        public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry)
        {
            if (_parsed.FirstOrDefault(e => e.Entry.Index == entry.Index) is not { } parsed)
                return ReadOnlyMemory<byte>.Empty;
            if (parsed.StorageType is 1 or 2)
            {
                byte[] buf = new byte[parsed.Eof];
                int copied = 0;
                foreach (int blk in parsed.DataBlocks)
                {
                    if (copied >= buf.Length) break;
                    int take = Math.Min(BlockSize, buf.Length - copied);
                    _data.AsSpan(blk * BlockSize, take).CopyTo(buf.AsSpan(copied));
                    copied += take;
                }
                return buf;
            }
            return ReadOnlyMemory<byte>.Empty;
        }

        public MediaPreview Preview(MediaEntry entry)
        {
            byte[] raw = ReadEntry(entry).ToArray();
            string text = entry.Type == "TXT"
                ? Encoding.ASCII.GetString(raw).Replace('\r', '\n')
                : string.Empty;
            return new MediaPreview(entry.Name, text, entry.Type == "TXT" ? "Tekst ASCII" : "Dane binarne", raw);
        }

        public bool WriteFile(string name, ReadOnlySpan<byte> data, string? fileType = null)
        {
            if (!HasValidHeader()) return false;
            string cleanName = NormalizeProDosName(name);
            byte typeCode = ParseFileTypeCode(fileType ?? Path.GetExtension(cleanName));

            _ = DeleteFile(cleanName);

            int blocksNeeded = Math.Max(1, (data.Length + BlockSize - 1) / BlockSize);
            if (blocksNeeded > 256) return false; // seedling (1) or sapling (<=256)
            bool sapling = blocksNeeded > 1;
            int totalAlloc = blocksNeeded + (sapling ? 1 : 0);

            List<int> allocated = AllocateFreeBlocks(totalAlloc);
            if (allocated.Count < totalAlloc) return false;

            int keyBlock = allocated[0];
            int dataStartIdx = sapling ? 1 : 0;
            if (sapling)
            {
                Array.Clear(_data, keyBlock * BlockSize, BlockSize);
                for (int i = 0; i < blocksNeeded; i++)
                {
                    int blk = allocated[dataStartIdx + i];
                    _data[keyBlock * BlockSize + i] = (byte)(blk & 0xFF);
                    _data[keyBlock * BlockSize + 256 + i] = (byte)((blk >> 8) & 0xFF);
                }
            }

            for (int i = 0; i < blocksNeeded; i++)
            {
                int blk = allocated[dataStartIdx + i];
                Array.Clear(_data, blk * BlockSize, BlockSize);
                int offset = i * BlockSize;
                int len = Math.Min(BlockSize, Math.Max(0, data.Length - offset));
                if (len > 0) data.Slice(offset, len).CopyTo(_data.AsSpan(blk * BlockSize));
            }

            if (!TryFindFreeDirectorySlot(out int dirBlock, out int slotOffset))
            {
                foreach (int blk in allocated) SetBlockUsed(_data, _bitmapBlock, blk, used: false);
                return false;
            }

            Span<byte> entry = _data.AsSpan(slotOffset, EntryLength);
            entry.Clear();
            entry[0] = (byte)(((sapling ? 2 : 1) << 4) | cleanName.Length);
            Encoding.ASCII.GetBytes(cleanName).CopyTo(entry.Slice(1));
            entry[0x10] = typeCode;
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(0x11, 2), (ushort)keyBlock);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(0x13, 2), (ushort)totalAlloc);
            entry[0x15] = (byte)(data.Length & 0xFF);
            entry[0x16] = (byte)((data.Length >> 8) & 0xFF);
            entry[0x17] = (byte)((data.Length >> 16) & 0xFF);
            entry[0x1E] = 0xE3;
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(0x25, 2), (ushort)VolumeDirBlock);

            int b2 = VolumeDirBlock * BlockSize;
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(b2 + 0x25, 2));
            BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(b2 + 0x25, 2), (ushort)(count + 1));

            Reload();
            return true;
        }

        public bool DeleteFile(string name)
        {
            if (!HasValidHeader()) return false;
            string cleanName = NormalizeProDosName(name);
            ProDosEntry? target = _parsed.FirstOrDefault(e => e.Entry.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase));
            if (target is null) return false;

            _data[target.SlotOffset] = 0x00;
            foreach (int blk in target.Blocks) SetBlockUsed(_data, _bitmapBlock, blk, used: false);

            int b2 = VolumeDirBlock * BlockSize;
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(b2 + 0x25, 2));
            if (count > 0) BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(b2 + 0x25, 2), (ushort)(count - 1));

            Reload();
            return true;
        }

        private bool HasValidHeader()
        {
            int b2 = VolumeDirBlock * BlockSize;
            return _totalBlocks > 6 && (_data[b2 + 4] & 0xF0) == 0xF0 && _data[b2 + 0x23] == EntryLength;
        }

        private List<int> AllocateFreeBlocks(int count)
        {
            var result = new List<int>(count);
            for (int blk = _bitmapBlock + 1; blk < _totalBlocks && result.Count < count; blk++)
            {
                if (IsBlockFree(_data, _bitmapBlock, blk))
                {
                    SetBlockUsed(_data, _bitmapBlock, blk, used: true);
                    result.Add(blk);
                }
            }
            if (result.Count < count)
            {
                foreach (int blk in result) SetBlockUsed(_data, _bitmapBlock, blk, used: false);
                result.Clear();
            }
            return result;
        }

        private bool TryFindFreeDirectorySlot(out int dirBlock, out int slotOffset)
        {
            int blk = VolumeDirBlock;
            while (blk > 0 && blk < _totalBlocks)
            {
                int baseOff = blk * BlockSize;
                int startSlot = blk == VolumeDirBlock ? 1 : 0;
                for (int slot = startSlot; slot < EntriesPerBlock; slot++)
                {
                    int off = baseOff + 4 + slot * EntryLength;
                    if ((_data[off] & 0xF0) == 0)
                    {
                        dirBlock = blk;
                        slotOffset = off;
                        return true;
                    }
                }
                blk = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(baseOff + 2, 2));
            }
            dirBlock = 0;
            slotOffset = 0;
            return false;
        }

        private void Reload()
        {
            _parsed.Clear();
            _entries.Clear();
            _blockOwners.Clear();

            if (!HasValidHeader())
            {
                _title = string.Empty;
                return;
            }

            int b2 = VolumeDirBlock * BlockSize;
            int nameLen = _data[b2 + 4] & 0x0F;
            _title = Encoding.ASCII.GetString(_data, b2 + 5, Math.Min(15, nameLen));
            _bitmapBlock = Math.Clamp(BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(b2 + 0x27, 2)), 2, _totalBlocks - 1);

            int blk = VolumeDirBlock;
            int index = 0;
            while (blk > 0 && blk < _totalBlocks)
            {
                _blockOwners[blk] = (-1, SectorState.System);
                int baseOff = blk * BlockSize;
                int startSlot = blk == VolumeDirBlock ? 1 : 0;
                for (int slot = startSlot; slot < EntriesPerBlock; slot++)
                {
                    int off = baseOff + 4 + slot * EntryLength;
                    byte stLen = _data[off];
                    int storageType = (stLen >> 4) & 0x0F;
                    int fnLen = stLen & 0x0F;
                    if (storageType == 0 || fnLen == 0) continue;

                    string name = Encoding.ASCII.GetString(_data, off + 1, Math.Min(15, fnLen));
                    byte ft = _data[off + 0x10];
                    string type = FormatFileType(ft);
                    ushort keyPtr = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(off + 0x11, 2));
                    ushort blocksUsed = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(off + 0x13, 2));
                    int eof = _data[off + 0x15] | (_data[off + 0x16] << 8) | (_data[off + 0x17] << 16);

                    var allBlocks = new List<int>();
                    var dataBlocks = new List<int>();
                    if (storageType == 1 && keyPtr > 0 && keyPtr < _totalBlocks)
                    {
                        allBlocks.Add(keyPtr);
                        dataBlocks.Add(keyPtr);
                    }
                    else if (storageType == 2 && keyPtr > 0 && keyPtr < _totalBlocks)
                    {
                        allBlocks.Add(keyPtr);
                        int maxBlks = Math.Min(256, (eof + BlockSize - 1) / BlockSize);
                        for (int i = 0; i < maxBlks; i++)
                        {
                            int db = _data[keyPtr * BlockSize + i] | (_data[keyPtr * BlockSize + 256 + i] << 8);
                            if (db > 0 && db < _totalBlocks) { allBlocks.Add(db); dataBlocks.Add(db); }
                        }
                    }

                    var mediaEntry = new MediaEntry(index, name, type, eof, $"{blocksUsed} blk");
                    _entries.Add(mediaEntry);
                    _parsed.Add(new ProDosEntry(mediaEntry, off, storageType, eof, allBlocks, dataBlocks));
                    foreach (int b in allBlocks) _blockOwners[b] = (index, SectorState.Used);
                    index++;
                }
                blk = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(baseOff + 2, 2));
            }
        }

        private static string FormatFileType(byte ft) => ft switch
        {
            0x04 => "TXT",
            0x06 => "BIN",
            0x0F => "DIR",
            0xFC => "BAS",
            0xFF => "SYS",
            _ => $"${ft:X2}",
        };

        private static byte ParseFileTypeCode(string hint) => hint.TrimStart('.').ToUpperInvariant() switch
        {
            "TXT" => 0x04,
            "BIN" => 0x06,
            "BAS" => 0xFC,
            "SYS" => 0xFF,
            _ => 0x04,
        };

        private sealed record ProDosEntry(
            MediaEntry Entry,
            int SlotOffset,
            int StorageType,
            int Eof,
            List<int> Blocks,
            List<int> DataBlocks);
    }
}
