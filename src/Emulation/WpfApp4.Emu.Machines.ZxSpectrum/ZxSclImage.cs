using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Expands a SINCLAIR SCL archive into a read-only TR-DOS disk.</summary>
public static class ZxSclImage
{
    public static ZxTrdImage Load(ReadOnlySpan<byte> image)
    {
        if (image.Length < 9 || !image[..8].SequenceEqual("SINCLAIR"u8))
            throw new InvalidDataException("Not an SCL archive.");
        int count = image[8];
        int dataOffset = 9 + count * 14;
        if (count > 128 || image.Length < dataOffset) throw new InvalidDataException("Invalid SCL directory.");
        int sectors = 0;
        for (int i = 0; i < count; i++) sectors += image[9 + i * 14 + 13];
        int end = dataOffset + sectors * 256;
        if (sectors > 2544 || (image.Length != end && image.Length != end + 4))
            throw new InvalidDataException("Invalid SCL data length.");
        if (image.Length == end + 4)
        {
            uint sum = 0;
            foreach (byte value in image[..end]) sum += value;
            if (BinaryPrimitives.ReadUInt32LittleEndian(image[end..]) != sum)
                throw new InvalidDataException("Invalid SCL checksum.");
        }

        byte[] disk = new byte[80 * 2 * 16 * 256];
        int logicalSector = 16;
        int source = dataOffset;
        for (int i = 0; i < count; i++)
        {
            Span<byte> entry = disk.AsSpan(i * 16, 16);
            image.Slice(9 + i * 14, 14).CopyTo(entry);
            entry[14] = (byte)(logicalSector % 16);
            entry[15] = (byte)(logicalSector / 16);
            int length = entry[13] * 256;
            image.Slice(source, length).CopyTo(disk.AsSpan(logicalSector * 256));
            source += length;
            logicalSector += entry[13];
        }
        Span<byte> info = disk.AsSpan(8 * 256, 256);
        info[0xE1] = (byte)(logicalSector % 16);
        info[0xE2] = (byte)(logicalSector / 16);
        info[0xE3] = 0x16;
        info[0xE4] = (byte)count;
        BinaryPrimitives.WriteUInt16LittleEndian(info[0xE5..], (ushort)(2560 - logicalSector));
        info[0xE7] = 0x10;
        "SCL     "u8.CopyTo(info[0xF5..]);
        return ZxTrdImage.Load(disk);
    }
}
