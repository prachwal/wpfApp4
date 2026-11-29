using System.IO;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>Kartridz Plus/4 z czterema 16-KiB oknami C1LO, C1HI, C2LO i C2HI.</summary>
public sealed class Plus4Cartridge
{
    public const int Bank = 0x4000;
    private readonly byte[][] _windows = new byte[4][];
    private byte[]? _bankedImage;
    private readonly ushort _hardwareType;
    private byte _bank;

    public Plus4Cartridge(string name, byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length is not (0x2000 or Bank or Bank * 2 or Bank * 4))
            throw new InvalidDataException($"Obraz kartridza Plus/4 ma {image.Length} B; obslugiwane sa 8, 16, 32 i 64 KB.");
        Name = name;
        MapRaw(image);
    }

    private Plus4Cartridge(string name, Plus4CrtImage crt)
    {
        Name = string.IsNullOrWhiteSpace(crt.Name) ? name : crt.Name;
        _hardwareType = crt.HardwareType;
        if (_hardwareType == 0) MapGeneric(crt.Chips);
        else if (_hardwareType is >= 1 and <= 4) MapBanked(crt.Chips);
        else throw new InvalidDataException($"Nieobslugiwany typ kartridza Plus/4 CRT: {_hardwareType}.");
    }

    private Plus4Cartridge(string name) => Name = name;

    public string Name { get; }
    public int SizeKb => _bankedImage?.Length / 1024 ?? _windows.Where(window => window is not null).Sum(window => window.Length) / 1024;

    public bool IsMapped(int bank, ushort address)
    {
        var window = WindowIndex(bank, address);
        if (window < 0) return false;
        if (_hardwareType == 1 || _hardwareType == 3) return window == 0;
        if (_hardwareType == 2) return window is 0 or 1;
        if (_hardwareType == 4) return window == 0;
        return _windows[window] is not null;
    }

    public byte Read(int bank, ushort address)
    {
        var window = WindowIndex(bank, address);
        if (window < 0 || !IsMapped(bank, address)) return 0xFF;
        var offset = address & (Bank - 1);
        if (_hardwareType is 1 or 3)
            return _bankedImage![(int)(((long)_bank * Bank + offset) % _bankedImage.Length)];
        if (_hardwareType == 2)
        {
            var halfLength = _bankedImage!.Length / 2;
            return _bankedImage[(int)((long)window * halfLength + ((long)_bank * Bank + offset) % halfLength)];
        }
        return _windows[window][offset];
    }

    public bool WriteRegister(ushort address, byte value)
    {
        var register = _hardwareType switch { 1 => 0xFDFE, 2 => 0xFDA0, 3 => 0xFE00, _ => -1 };
        if (address != register) return false;
        _bank = value;
        return true;
    }

    public void Reset() => _bank = 0;

    public static Plus4Cartridge Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (IsFunctionRom(path)) throw new InvalidDataException("Ten plik jest ROM-em funkcji 3+1 Plus/4, a nie kartridzem; wybierz model Plus/4, aby uzywac ROM-ow funkcji.");
        if (string.Equals(Path.GetExtension(path), ".crt", StringComparison.OrdinalIgnoreCase))
            return new Plus4Cartridge(Path.GetFileNameWithoutExtension(path), Plus4CrtFile.Load(path));
        var window = WindowFromSuffix(Path.GetExtension(path));
        var bytes = NormalizeRomData(File.ReadAllBytes(path));
        if (window >= 0)
        {
            if (bytes.Length is not (0x1000 or 0x2000 or Bank)) throw new InvalidDataException("Plik okna kartridza Plus/4 musi miec 4, 8 albo 16 KiB.");
            var cartridge = new Plus4Cartridge(Path.GetFileNameWithoutExtension(path));
            cartridge._windows[window] = Mirror(bytes);
            return cartridge;
        }
        return new Plus4Cartridge(Path.GetFileNameWithoutExtension(path), bytes);
    }

    public static Plus4Cartridge Load(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 1) return Load(paths[0]);
        if (paths.Count is < 2 or > 4) throw new InvalidDataException("Wybierz od 2 do 4 plikow okien kartridza Plus/4.");
        var cartridge = new Plus4Cartridge(string.Join(" + ", paths.Select(Path.GetFileNameWithoutExtension)));
        foreach (var path in paths)
        {
            if (IsFunctionRom(path)) throw new InvalidDataException("Plik ROM-u funkcji 3+1 nie moze byc oknem kartridza Plus/4.");
            var window = WindowFromSuffix(Path.GetExtension(path));
            if (window < 0) throw new InvalidDataException("Pliki wieloczescowego kartridza musza miec sufiks .c1l, .c1h, .c2l albo .c2h.");
            if (cartridge._windows[window] is not null) throw new InvalidDataException("Dwa pliki wskazuja to samo okno kartridza Plus/4.");
            var bytes = NormalizeRomData(File.ReadAllBytes(path));
            if (bytes.Length is not (0x1000 or 0x2000 or Bank)) throw new InvalidDataException("Plik okna kartridza Plus/4 musi miec 4, 8 albo 16 KiB.");
            cartridge._windows[window] = Mirror(bytes);
        }
        return cartridge;
    }

    private static byte[] NormalizeRomData(byte[] bytes)
    {
        if (bytes.Length is 0x2002 or Bank + 2 or (Bank * 2) + 2 or (Bank * 4) + 2) bytes = bytes[2..];
        return bytes;
    }

    private static int WindowFromSuffix(string extension) => extension.ToLowerInvariant() switch
    {
        ".c1l" => 0,
        ".c1h" => 1,
        ".c2l" => 2,
        ".c2h" => 3,
        _ => -1,
    };

    private static bool IsFunctionRom(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal);
        return name.Contains("3plus1", StringComparison.OrdinalIgnoreCase) || name.Contains("functionrom", StringComparison.OrdinalIgnoreCase);
    }

    private void MapRaw(byte[] image)
    {
        var count = image.Length / 0x2000;
        for (var i = 0; i < count; i++)
        {
            var window = i / 2;
            var half = i % 2;
            var slot = new byte[Bank];
            Buffer.BlockCopy(image, i * 0x2000, slot, half * 0x2000, 0x2000);
            if (image.Length == 0x2000) Buffer.BlockCopy(image, 0, slot, 0x2000, 0x2000);
            else if (image.Length == Bank) Buffer.BlockCopy(image, 0, slot, 0, Bank);
            _windows[window] = slot;
        }
    }

    private void MapGeneric(IReadOnlyList<Plus4CrtChip> chips)
    {
        foreach (var chip in chips)
        {
            if (chip.Type != 0 || chip.Bank > 1 || chip.LoadAddress is not (0x8000 or 0xC000) || chip.Data.Length is not (0x1000 or 0x2000 or Bank))
                throw new InvalidDataException("Nieprawidlowy pakiet CHIP dla ogolnego kartridza Plus/4.");
            var window = chip.Bank * 2 + (chip.LoadAddress == 0xC000 ? 1 : 0);
            if (_windows[window] is not null) throw new InvalidDataException("Powtorzone okno CHIP w Plus/4 CRT.");
            var mapped = Mirror(chip.Data);
            _windows[window] = mapped;
        }
    }

    private void MapBanked(IReadOnlyList<Plus4CrtChip> chips)
    {
        var expectedSize = _hardwareType switch
        {
            1 => chips.Count is 8 or 16 or 32 or 64 or 128 ? chips.Count * Bank : 0,
            2 => chips.Count is 128 or 256 ? chips.Count * Bank : 0,
            3 => chips.Count == 64 ? 1024 * 1024 : 0,
            4 => chips.Count == 1 && chips[0].Data.Length == 0x2000 ? 0x2000 : 0,
            _ => 0,
        };
        if (expectedSize == 0) throw new InvalidDataException("Nieprawidlowa liczba pakietow CHIP dla mappera Plus/4.");
        if (_hardwareType == 4)
        {
            if (chips[0].Bank != 0 || chips[0].LoadAddress != 0x8000) throw new InvalidDataException("Nieprawidlowy pakiet Speedy Plus/4.");
            _windows[0] = Mirror(chips[0].Data);
            return;
        }
        _bankedImage = new byte[expectedSize];
        if (_hardwareType == 2)
        {
            var seen = new HashSet<(ushort Bank, ushort Address)>();
            foreach (var chip in chips)
            {
                if (chip.Type != 0 || chip.Data.Length != Bank || chip.Bank >= chips.Count / 2 || chip.LoadAddress is not (0x8000 or 0xC000) || !seen.Add((chip.Bank, chip.LoadAddress)))
                    throw new InvalidDataException("Nieprawidlowy pakiet CHIP dla Plus/4 Multi.");
                var offset = (chip.LoadAddress == 0xC000 ? expectedSize / 2 : 0) + chip.Bank * Bank;
                Buffer.BlockCopy(chip.Data, 0, _bankedImage!, offset, Bank);
            }
            return;
        }
        var mappedBanks = new HashSet<ushort>();
        foreach (var chip in chips)
        {
            var maxBanks = expectedSize / Bank;
            if (chip.Type != 0 || chip.LoadAddress != 0x8000 || chip.Bank >= maxBanks || chip.Data.Length != Bank || !mappedBanks.Add(chip.Bank))
                throw new InvalidDataException("Nieprawidlowy pakiet CHIP dla bankowanego kartridza Plus/4.");
            Buffer.BlockCopy(chip.Data, 0, _bankedImage!, chip.Bank * Bank, Bank);
        }
    }

    private static byte[] Mirror(byte[] data)
    {
        var result = new byte[Bank];
        for (var offset = 0; offset < Bank; offset++) result[offset] = data[offset % data.Length];
        return result;
    }

    private static int WindowIndex(int bank, ushort address) => address is >= 0x8000 and < 0xC000
        ? bank == 2 ? 0 : bank == 3 ? 2 : -1
        : address >= 0xC000 ? bank == 2 ? 1 : bank == 3 ? 3 : -1 : -1;
}

/// <summary>Gniazdo kartridza maszyny (implementuje <see cref="Plus4Bus"/>).</summary>
public interface IPlus4ExpansionPort
{
    Plus4Cartridge? Cartridge { get; }
    void Insert(Plus4Cartridge cartridge);
    void Eject();
    void PressReset();
}
