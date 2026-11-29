using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>Kartridz VIC-20: ROM w oknach $2000/$4000/$6000/$A000 i opcjonalnie rejestr banku w I/O2 ($9800).</summary>
public interface IVic20Cartridge
{
    string Name { get; }

    /// <summary>Opis do paska stanu, np. „8 KB @ $A000”.</summary>
    string Description { get; }

    bool TryRead(ushort address, out byte value);

    /// <summary>true = kartridz skonsumowal zapis (ROM albo rejestr banku), RAM pod spodem nie jest zmieniany.</summary>
    bool TryWrite(ushort address, byte value);

    void Reset();
}

/// <summary>Gniazdo kartridza maszyny (implementuje <see cref="Vic20Bus"/>).</summary>
public interface IVic20ExpansionPort
{
    IVic20Cartridge? Cartridge { get; }

    /// <summary>Wklada kartridz i resetuje komputer (KERNAL sam uruchamia kartridz z sygnatura A0CBM pod $A004).</summary>
    void Insert(IVic20Cartridge cartridge);

    void Eject();
    void PressReset();
}

public sealed class Vic20RomCartridge : IVic20Cartridge
{
    public const ushort BankRegister = 0x9800;
    private static readonly (ushort Start, int Length)[] Windows = [(0x0400, 0x0C00), (0x2000, 0x2000), (0x4000, 0x2000), (0x6000, 0x2000), (0xA000, 0x2000)];

    // okno (adres poczatkowy) -> numer banku -> dane; bez bankowania jest jeden bank 0
    private readonly Dictionary<ushort, SortedDictionary<int, (byte[] Data, bool Writable)>> _regions = [];
    private int _bank;

    public Vic20RomCartridge(string name, IEnumerable<(ushort Start, int Bank, byte[] Data)> pieces)
        : this(name, pieces.Select(piece => (piece.Start, piece.Bank, piece.Data, false)))
    {
    }

    public Vic20RomCartridge(string name, IEnumerable<(ushort Start, int Bank, byte[] Data, bool Writable)> pieces)
    {
        Name = name;
        foreach (var (start, bank, data, writable) in pieces)
        {
            if (data.Length == 0 || !Windows.Any(w => start >= w.Start && start + data.Length <= w.Start + w.Length))
                throw new InvalidDataException($"Dane kartridza (${start:X4}, {data.Length} B) nie mieszcza sie w oknie VIC-20 ($2000, $4000, $6000 albo $A000, do 8 KB).");
            if (!_regions.TryGetValue(start, out var banks)) _regions[start] = banks = [];
            banks[bank] = (data, writable);
        }
        if (_regions.Count == 0) throw new InvalidDataException("Kartridz nie zawiera danych.");
        Banked = _regions.Values.Any(banks => banks.Count > 1);
        var total = _regions.Values.Sum(banks => banks.Values.Sum(piece => piece.Data.Length));
        Description = $"{total / 1024} KB @ {string.Join(", ", _regions.Keys.Order().Select(start => $"${start:X4}"))}{(Banked ? $" ({_regions.Values.Max(banks => banks.Count)} banki)" : string.Empty)}";
    }

    public string Name { get; }
    public string Description { get; }
    public bool Banked { get; }

    public bool TryRead(ushort address, out byte value)
    {
        if (Banked && address == BankRegister) { value = (byte)_bank; return true; }
        foreach (var (start, banks) in _regions)
        {
            if (address < start) continue;
            var piece = banks.TryGetValue(_bank, out var active) ? active : banks.Values.First();
            var relative = address - start;
            if (relative >= (piece.Writable ? piece.Data.Length : WindowLength(start))) continue;
            value = piece.Data[relative % piece.Data.Length];
            return true;
        }
        value = 0;
        return false;
    }

    public bool TryWrite(ushort address, byte value)
    {
        if (Banked && address == BankRegister)
        {
            if (_regions.Values.Any(banks => banks.ContainsKey(value))) _bank = value;
            return true;
        }
        foreach (var (start, banks) in _regions)
        {
            if (address < start) continue;
            var piece = banks.TryGetValue(_bank, out var active) ? active : banks.Values.First();
            var relative = address - start;
            if (relative >= (piece.Writable ? piece.Data.Length : WindowLength(start))) continue;
            if (piece.Writable) piece.Data[relative] = value;
            return true;
        }
        return false;
    }

    public void Reset() => _bank = 0;

    private static int WindowLength(ushort start)
    {
        var window = Windows.First(window => start >= window.Start && start < window.Start + window.Length);
        return window.Start + window.Length - start;
    }
}

/// <summary>Wczytuje kartridze VIC-20: .prg (adres ladowania w oknie), .crt (jeden lub wiele pakietow CHIP, takze bankowane) i surowe .bin 4K/8K pod $A000.</summary>
public static class Vic20CartridgeLoader
{
    public static IVic20Cartridge Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var name = Path.GetFileNameWithoutExtension(path);
        var bytes = File.ReadAllBytes(path);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".prg":
                if (bytes.Length < 3) throw new InvalidDataException("Plik PRG jest za krotki.");
                return new Vic20RomCartridge(name, [((ushort)(bytes[0] | (bytes[1] << 8)), 0, bytes[2..])]);
            case ".crt":
                return LoadCrt(name, bytes);
            default:
                if (bytes.Length is not (0x1000 or 0x2000))
                    throw new InvalidDataException($"Surowy obraz '{Path.GetFileName(path)}' ma {bytes.Length} B; obslugiwane sa 4 KB i 8 KB (RAM-y 3K/8K/16K... to rozszerzenia pamieci: wybierz je w sekcji Pamiec).");
                return new Vic20RomCartridge(name, [(0xA000, 0, bytes)]);
        }
    }

    private static IVic20Cartridge LoadCrt(string fallbackName, byte[] data)
    {
        if (data.Length < 0x40 || !data.AsSpan(0, 16).SequenceEqual("VIC20 CARTRIDGE "u8))
            throw new InvalidDataException("To nie jest plik CRT VIC-20 (brak sygnatury VIC20 CARTRIDGE).");
        var headerLength = Math.Max((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(0x10)), 0x40);
        if (headerLength > data.Length) throw new InvalidDataException("Naglowek CRT jest dluzszy niz plik.");
        var hardwareType = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(0x16));
        if (hardwareType is not (0 or 5 or 7)) throw new InvalidDataException($"Nieobslugiwany typ kartridza VIC-20 CRT: {hardwareType}.");
        var name = Encoding.ASCII.GetString(data, 0x20, 32).Trim('\0', ' ');
        var pieces = new List<(ushort Start, int Bank, byte[] Data, bool Writable)>();
        var flashChips = new List<(int Bank, byte[] Data)>();
        for (var offset = headerLength; offset < data.Length;)
        {
            if (data.Length - offset < 16 || !data.AsSpan(offset, 4).SequenceEqual("CHIP"u8))
                throw new InvalidDataException($"Oczekiwano pakietu CHIP pod offsetem {offset:X}.");
            var packet = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 4));
            var bank = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 10));
            var load = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 12));
            var size = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 14));
            var chipType = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 8));
            if (packet < 16 + size || offset + packet > data.Length) throw new InvalidDataException($"Pakiet CHIP pod offsetem {offset:X} jest ucięty.");
            var payload = data.AsSpan(offset + 16, size).ToArray();
            if (hardwareType == 5)
            {
                if (chipType != 2 || load != 0xA000 || size != 0x2000)
                    throw new InvalidDataException("Final Expansion wymaga pakietow CHIP typu Flash ROM po 8 KB pod $A000.");
                flashChips.Add((bank, payload));
            }
            else
            {
                if (chipType is not (0 or 1)) throw new InvalidDataException($"Nieobslugiwany typ pamieci CHIP w CRT: {chipType}.");
                pieces.Add((load, bank, payload, chipType == 1));
            }
            offset += packet;
        }
        if (hardwareType == 5) return new Vic20FinalExpansionCartridge(flashChips);
        if (hardwareType == 7) pieces.Add((0x0400, 0, new byte[0x0C00], true));
        return new Vic20RomCartridge(string.IsNullOrWhiteSpace(name) ? fallbackName : name, pieces);
    }
}
