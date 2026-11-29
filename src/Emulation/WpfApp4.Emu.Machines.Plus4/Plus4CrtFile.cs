using System.Buffers.Binary;
using System.Text;

namespace WpfApp4.Emu.Machines.Plus4;

public sealed record Plus4CrtChip(ushort Type, ushort Bank, ushort LoadAddress, byte[] Data);

public sealed record Plus4CrtImage(ushort HardwareType, string Name, IReadOnlyList<Plus4CrtChip> Chips);

/// <summary>Parser formatu CRT dla Commodore 16 / Plus/4.</summary>
public static class Plus4CrtFile
{
    private const int HeaderSize = 0x40;
    private const int ChipHeaderSize = 0x10;
    private static ReadOnlySpan<byte> Signature => "PLUS4 CARTRIDGE "u8;

    public static Plus4CrtImage Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllBytes(path));
    }

    public static Plus4CrtImage Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize) throw new InvalidDataException("Nagłówek Plus/4 CRT jest niekompletny.");
        if (!data[..16].SequenceEqual(Signature)) throw new InvalidDataException("Nieprawidłowa sygnatura Plus/4 CRT.");

        var headerLength = BinaryPrimitives.ReadUInt32BigEndian(data[0x10..]);
        if (headerLength < HeaderSize || headerLength > data.Length) throw new InvalidDataException("Nieprawidłowa długość nagłówka Plus/4 CRT.");

        var hardwareType = BinaryPrimitives.ReadUInt16BigEndian(data[0x16..]);
        var name = Encoding.ASCII.GetString(data.Slice(0x20, 0x20)).TrimEnd('\0');
        var chips = new List<Plus4CrtChip>();
        var offset = checked((int)headerLength);
        while (offset < data.Length)
        {
            if (data.Length - offset < ChipHeaderSize) throw new InvalidDataException("Niekompletny nagłówek CHIP w Plus/4 CRT.");
            var packet = data[offset..];
            if (!packet[..4].SequenceEqual("CHIP"u8)) throw new InvalidDataException("Nieprawidłowa sygnatura CHIP w Plus/4 CRT.");

            var packetLength = BinaryPrimitives.ReadUInt32BigEndian(packet[4..]);
            var chipType = BinaryPrimitives.ReadUInt16BigEndian(packet[8..]);
            var bank = BinaryPrimitives.ReadUInt16BigEndian(packet[10..]);
            var loadAddress = BinaryPrimitives.ReadUInt16BigEndian(packet[12..]);
            var imageSize = BinaryPrimitives.ReadUInt16BigEndian(packet[14..]);
            if (packetLength != ChipHeaderSize + imageSize || packetLength > packet.Length)
                throw new InvalidDataException("Nieprawidłowa długość pakietu CHIP w Plus/4 CRT.");

            chips.Add(new Plus4CrtChip(chipType, bank, loadAddress, packet.Slice(ChipHeaderSize, imageSize).ToArray()));
            offset = checked(offset + (int)packetLength);
        }

        if (chips.Count == 0) throw new InvalidDataException("Plus/4 CRT nie zawiera pakietów CHIP.");
        return new Plus4CrtImage(hardwareType, name, chips);
    }
}
