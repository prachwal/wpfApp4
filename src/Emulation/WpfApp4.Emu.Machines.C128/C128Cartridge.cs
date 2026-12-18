using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WpfApp4.Emu.Machines.C128;

/// <summary>Generic C128 external function ROM, as described by VICE CRT type 0.</summary>
public sealed class C128Cartridge
{
    private readonly byte[] _rom;

    private C128Cartridge(byte[] rom)
    {
        _rom = rom;
        Hash = Convert.ToHexString(SHA256.HashData(rom));
    }

    public string Hash { get; }
    internal byte Read(ushort address) => _rom[address & 0x7FFF];

    public static C128Cartridge Parse(ReadOnlySpan<byte> data)
    {
        static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);
        static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32BigEndian(bytes);
        if (data.Length < 64 || !data[..16].SequenceEqual("C128 CARTRIDGE  "u8)
            || U16(data[0x16..]) != 0) throw new InvalidDataException("Expected a generic C128 CRT image.");
        uint header = U32(data[0x10..]);
        if (header < 64 || header > data.Length) throw new InvalidDataException("Invalid CRT header.");
        byte[] rom = new byte[0x8000];
        Array.Fill(rom, (byte)0xFF);
        bool low = false, high = false;
        for (int offset = (int)header; offset < data.Length;)
        {
            var packet = data[offset..];
            if (packet.Length < 16 || !packet[..4].SequenceEqual("CHIP"u8)) throw new InvalidDataException("Invalid CRT chip header.");
            uint length = U32(packet[4..]);
            ushort type = U16(packet[8..]), bank = U16(packet[10..]), address = U16(packet[12..]), size = U16(packet[14..]);
            if (type != 0 || bank != 0 || address is not (0x8000 or 0xC000) || size is not (0x2000 or 0x4000)
                || length < 16 + size || length > packet.Length || (address == 0x8000 ? low : high))
                throw new InvalidDataException("Unsupported C128 CRT chip.");
            int start = address == 0x8000 ? 0 : 0x4000;
            packet.Slice(16, size).CopyTo(rom.AsSpan(start));
            if (size == 0x2000) packet.Slice(16, size).CopyTo(rom.AsSpan(start + size));
            if (address == 0x8000) low = true; else high = true;
            offset += (int)length;
        }
        if (!low && !high) throw new InvalidDataException("CRT contains no ROM chips.");
        return new(rom);
    }
}
