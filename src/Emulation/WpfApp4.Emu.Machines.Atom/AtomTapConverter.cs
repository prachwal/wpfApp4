using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Atom;

internal static class AtomTapConverter
{
    // ATM/TAP is a memory image. COS adds a named header and checksum to each page.
    public static byte[][] EncodeBlocks(ReadOnlySpan<byte> image)
    {
        if (image.Length < 22) throw new InvalidDataException("Invalid Atom TAP header.");
        int load = BinaryPrimitives.ReadUInt16LittleEndian(image[16..]);
        int exec = BinaryPrimitives.ReadUInt16LittleEndian(image[18..]);
        int size = BinaryPrimitives.ReadUInt16LittleEndian(image[20..]);
        if (size == 0 || size != image.Length - 22 || load + size > 65536)
            throw new InvalidDataException("Invalid Atom TAP length or address range.");

        ReadOnlySpan<byte> name = image[..16];
        int end = name.Length;
        while (end > 0 && name[end - 1] is 0 or 0x20) end--;
        name = name[..end];
        if (name.Length > 13) throw new InvalidDataException("Atom COS names may contain at most 13 characters.");
        foreach (byte value in name)
            if (value is < 0x20 or > 0x7E) throw new InvalidDataException("Invalid Atom TAP name.");

        byte[][] blocks = new byte[(size + 255) / 256][];
        for (int number = 0, offset = 0; number < blocks.Length; number++)
        {
            int count = Math.Min(256, size - offset);
            byte[] block = new byte[4 + name.Length + 1 + 8 + count + 1];
            int p = 0;
            for (int i = 0; i < 4; i++) block[p++] = 0x2A;
            name.CopyTo(block.AsSpan(p));
            p += name.Length;
            block[p++] = 0x0D;
            block[p++] = (byte)(0x40 | (number < blocks.Length - 1 ? 0x80 : 0) | (number > 0 ? 0x20 : 0));
            block[p++] = (byte)(number >> 8);
            block[p++] = (byte)number;
            block[p++] = (byte)(count - 1);
            block[p++] = (byte)(exec >> 8);
            block[p++] = (byte)exec;
            block[p++] = (byte)((load + offset) >> 8);
            block[p++] = (byte)(load + offset);
            image.Slice(22 + offset, count).CopyTo(block.AsSpan(p));
            byte checksum = 0;
            foreach (byte value in block.AsSpan(0, block.Length - 1)) checksum = unchecked((byte)(checksum + value));
            block[^1] = checksum;
            blocks[number] = block;
            offset += count;
        }
        return blocks;
    }
}
