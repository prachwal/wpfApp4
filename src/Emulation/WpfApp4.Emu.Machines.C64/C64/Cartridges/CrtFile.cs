using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace WpfApp4.Emu.Machines.C64.Cartridges;

public sealed record CrtChip(int Bank, ushort LoadAddress, byte[] Data, ushort ChipType = 0);

/// <param name="Exrom">Linia /EXROM aktywna (niski).</param>
/// <param name="Game">Linia /GAME aktywna (niski).</param>
public sealed record CrtImage(int HardwareType, bool Exrom, bool Game, string Name, IReadOnlyList<CrtChip> Chips);

/// <summary>Plik .crt kartridża C64: nagłówek (typ sprzętu, linie GAME/EXROM, nazwa) i pakiety CHIP (liczby big-endian).</summary>
public static class CrtFile
{
    private const int MinHeaderLength = 0x40;
    private const int ChipHeaderLength = 16;

    public static CrtImage Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < MinHeaderLength || !data[..16].SequenceEqual("C64 CARTRIDGE   "u8))
            throw new InvalidDataException("To nie jest plik CRT (brak sygnatury C64 CARTRIDGE).");
        var headerLength = (int)BinaryPrimitives.ReadUInt32BigEndian(data[0x10..]);
        if (headerLength < MinHeaderLength) headerLength = MinHeaderLength; // stare narzędzia zapisują $20
        if (headerLength > data.Length) throw new InvalidDataException("Nagłówek CRT jest dłuższy niż plik.");
        var type = BinaryPrimitives.ReadUInt16BigEndian(data[0x16..]);
        var exrom = data[0x18] == 0;
        var game = data[0x19] == 0;
        var name = Encoding.ASCII.GetString(data.Slice(0x20, 32)).Trim('\0', ' ');

        var chips = new List<CrtChip>();
        var offset = headerLength;
        while (offset < data.Length)
        {
            if (data.Length - offset < ChipHeaderLength || !data.Slice(offset, 4).SequenceEqual("CHIP"u8))
                throw new InvalidDataException($"Oczekiwano pakietu CHIP pod offsetem {offset:X}.");
            var packetLength = (int)BinaryPrimitives.ReadUInt32BigEndian(data[(offset + 4)..]);
            var chipType = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 8)..]);
            var bank = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 10)..]);
            var load = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 12)..]);
            var size = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 14)..]);
            if (size is not (0x1000 or 0x2000 or 0x4000)) throw new InvalidDataException($"Pakiet CHIP pod offsetem {offset:X} ma nieobsługiwany rozmiar {size} B.");
            if (packetLength < ChipHeaderLength + size || offset + packetLength > data.Length) throw new InvalidDataException($"Pakiet CHIP pod offsetem {offset:X} jest ucięty.");
            if (load is not (0x8000 or 0xA000 or 0xE000 or 0xF000)) throw new InvalidDataException($"Pakiet CHIP pod offsetem {offset:X} ma nieobsługiwany adres ładowania {load:X4}.");
            if (bank >= 256) throw new InvalidDataException($"Pakiet CHIP pod offsetem {offset:X} ma numer banku {bank}.");
            if (chipType != 1) chips.Add(new CrtChip(bank, load, data.Slice(offset + ChipHeaderLength, size).ToArray(), chipType)); // 1 = RAM, bez danych
            offset += packetLength;
        }
        if (chips.Count == 0) throw new InvalidDataException("Plik CRT nie zawiera żadnego układu ROM.");
        return new CrtImage(type, exrom, game, name, chips);
    }

    public static IC64Cartridge Load(string path)
    {
        var data = File.ReadAllBytes(path);
        if (Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            var (exrom, game) = data.Length switch
            {
                0x2000 => (true, false),
                0x4000 => (true, true),
                _ => throw new InvalidDataException($"Surowy kartridż C64 musi mieć 8 KB lub 16 KB; plik ma {data.Length} B.")
            };
            return C64Cartridges.Create(new CrtImage(0, exrom, game, Path.GetFileNameWithoutExtension(path), [new CrtChip(0, 0x8000, data)]));
        }
        return C64Cartridges.Create(Parse(data));
    }

    public static string TypeName(int type) => type switch
    {
        0 => "Normal",
        1 => "Action Replay",
        3 => "Final Cartridge III",
        4 => "Simons' BASIC",
        5 => "Ocean",
        7 => "Fun Play / Power Play",
        8 => "Super Games",
        10 => "Epyx FastLoad",
        11 => "Westermann Learning",
        12 => "Rex Utility",
        15 => "C64 Game System / System 3",
        16 => "Warp Speed",
        17 => "Dinamic",
        18 => "Zaxxon / Super Zaxxon",
        19 => "Magic Desk",
        21 => "Comal-80",
        32 => "EasyFlash",
        63 => "ZIPP-CODE 48",
        ReuCartridge.ReuHardwareType => "REU 1700/1764/1750",
        _ => $"typ {type}"
    };
}
