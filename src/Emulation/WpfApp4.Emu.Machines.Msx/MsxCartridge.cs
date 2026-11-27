namespace WpfApp4.Emu.Machines.Msx;

/// <summary>Mapper kartridża MSX1 (slot 1). Odczyt poza oknem mappera zwraca 0xFF.</summary>
public enum MsxCartridgeType
{
    Linear,
    Ascii8,
    Ascii16,
    Konami4,
    Konami5,
}

/// <summary>Kartridż w slocie 1. Zapis steruje bankami (lub SCC w Konami5); reszta ignorowana.</summary>
public interface IMsxCartridge
{
    MsxCartridgeType Type { get; }
    string Name { get; }
    int Size { get; }
    byte Read(ushort address);
    void Write(ushort address, byte value);
    void Reset();
}

/// <summary>Port slotu kartridża – implementacja w kroku 6 (<c>MsxMemory</c>).</summary>
public interface IMsxCartridgePort
{
    IMsxCartridge? Cartridge { get; }
    void Insert(IMsxCartridge cartridge);
    void Eject();
    void PressReset();
}

/// <summary>
/// Ładowanie kartridża z pliku lub bajtów, wybór mappera i autodetekcja (&gt; 32 KB).
/// Port z personal-003 <c>Msx.Machines.Msx1</c> (<c>MsxCartridgeImage</c>, mappery) i testów <c>MsxCartridgeMapperTests</c>.
/// Poprawki: odczyt poza oknem = 0xFF bez <c>Contains</c>; ASCII8/ASCII16 po Reset = bank 0 we wszystkich oknach;
/// Konami5 tylko pamięć SCC (bez dźwięku); rozmiar nie-8 KB → <see cref="InvalidDataException"/> z nazwą.
/// </summary>
public static class MsxCartridgeImage
{
    private const int Block = 8 * 1024;
    private const string MapperSuffix = "?mapper=";

    /// <summary>Wczytuje plik; sufiks <c>plik.rom?mapper=konami4</c> wymusza typ.</summary>
    public static IMsxCartridge Load(string path)
    {
        var file = path;
        MsxCartridgeType? forced = null;
        var marker = path.LastIndexOf(MapperSuffix, StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
        {
            file = path[..marker];
            var mapper = path[(marker + MapperSuffix.Length)..];
            if (!Enum.TryParse<MsxCartridgeType>(mapper, ignoreCase: true, out var type) || !Enum.IsDefined(type))
                throw new ArgumentException($"Nieznany mapper '{mapper}' w '{path}'.", nameof(path));
            forced = type;
        }
        return Create(File.ReadAllBytes(file), Path.GetFileNameWithoutExtension(file), forced);
    }

    public static IMsxCartridge Create(byte[] rom, string name, MsxCartridgeType? forced = null)
    {
        if (rom.Length % Block != 0)
            throw new InvalidDataException($"{name}: rozmiar {rom.Length} B nie jest wielokrotnością 8 KB.");

        return (forced ?? Detect(rom)) switch
        {
            MsxCartridgeType.Linear => new LinearCartridge(rom, name),
            MsxCartridgeType.Ascii8 => new Ascii8Cartridge(rom, name),
            MsxCartridgeType.Ascii16 => new Ascii16Cartridge(rom, name),
            MsxCartridgeType.Konami4 => new Konami4Cartridge(rom, name),
            MsxCartridgeType.Konami5 => new Konami5Cartridge(rom, name),
            _ => throw new NotSupportedException(),
        };
    }

    /// <summary>
    /// ≤ 32 KB → Linear. Większe: zlicza <c>LD (nnnn),A</c> (opkod 0x32) z adresem rejestru mappera;
    /// największa suma wygrywa, remis → ASCII8 (jak openMSX/blueMSX).
    /// </summary>
    public static MsxCartridgeType Detect(ReadOnlySpan<byte> rom)
    {
        if (rom.Length <= 32 * 1024)
            return MsxCartridgeType.Linear;

        var ascii8 = 0;
        var ascii16 = 0;
        var konami4 = 0;
        var konami5 = 0;
        for (var i = 0; i + 2 < rom.Length; i++)
        {
            if (rom[i] != 0x32)
                continue;

            switch (rom[i + 1] | (rom[i + 2] << 8))
            {
                case 0x5000 or 0x9000 or 0xB000: konami5++; break;
                case 0x4000 or 0x8000 or 0xA000: konami4++; break;
                case 0x6800 or 0x7800: ascii8++; break;
                case 0x77FF: ascii16++; break;
                case 0x6000 or 0x7000: ascii8++; ascii16++; break;
            }
        }

        var best = MsxCartridgeType.Ascii8;
        var bestScore = ascii8;
        foreach (var (type, score) in new[] { (MsxCartridgeType.Ascii16, ascii16), (MsxCartridgeType.Konami4, konami4), (MsxCartridgeType.Konami5, konami5) })
            if (score > bestScore)
            {
                best = type;
                bestScore = score;
            }
        return best;
    }
}

internal abstract class MsxRomCartridge(byte[] rom, string name) : IMsxCartridge
{
    protected const int BankSize = 8 * 1024;
    protected readonly byte[] Rom = rom;

    public abstract MsxCartridgeType Type { get; }
    public string Name { get; } = name;
    public int Size => Rom.Length;
    public abstract byte Read(ushort address);
    public abstract void Write(ushort address, byte value);
    public abstract void Reset();
}

internal sealed class LinearCartridge : MsxRomCartridge
{
    private readonly ushort start;

    public LinearCartridge(byte[] rom, string name) : base(rom, name)
    {
        if (rom.Length is not (8 * 1024 or 16 * 1024 or 32 * 1024))
            throw new ArgumentException("Linear MSX cartridge ROM must be 8, 16 or 32 KiB.", nameof(rom));

        start = rom.Length == 16 * 1024 && IsBasicText(rom) ? (ushort)0x8000 : (ushort)0x4000;
    }

    public override MsxCartridgeType Type => MsxCartridgeType.Linear;

    public override byte Read(ushort address) =>
        address >= start && address < start + Rom.Length ? Rom[address - start] : (byte)0xFF;

    public override void Write(ushort address, byte value)
    {
    }

    public override void Reset()
    {
    }

    // Nagłówek "AB" z adresem tekstu w 0x8000–0xBFFF → BASIC-owy kartridż ładowany pod 0x8000.
    private static bool IsBasicText(byte[] rom) =>
        rom[0] == 0x41 && rom[1] == 0x42 && BitConverter.ToUInt16(rom, 8) is >= 0x8000 and < 0xC000;
}

internal sealed class Ascii8Cartridge : MsxRomCartridge
{
    private readonly int[] banks = new int[4];

    public Ascii8Cartridge(byte[] rom, string name) : base(rom, name)
    {
        if (rom.Length < 64 * 1024 || rom.Length % BankSize != 0)
            throw new ArgumentException("ASCII8 cartridge ROM must be at least 64 KiB and a multiple of 8 KiB.", nameof(rom));

        for (var window = 0; window < banks.Length; window++)
            banks[window] = window;
    }

    public override MsxCartridgeType Type => MsxCartridgeType.Ascii8;

    public override byte Read(ushort address)
    {
        if (address is < 0x4000 or >= 0xC000) return 0xFF;
        return Rom[banks[(address - 0x4000) / BankSize] * BankSize + (address - 0x4000) % BankSize];
    }

    public override void Write(ushort address, byte value)
    {
        if (address is < 0x6000 or >= 0x8000) return;
        banks[(address - 0x6000) / 0x800] = value % (Rom.Length / BankSize);
    }

    public override void Reset() => Array.Fill(banks, 0);
}

internal sealed class Ascii16Cartridge : MsxRomCartridge
{
    private const int Bank = 16 * 1024;
    private readonly int[] banks = new int[2];

    public Ascii16Cartridge(byte[] rom, string name) : base(rom, name)
    {
        if (rom.Length < 32 * 1024 || rom.Length % Bank != 0)
            throw new ArgumentException("ASCII16 cartridge ROM must be at least 32 KiB and a multiple of 16 KiB.", nameof(rom));

        banks[1] = 1;
    }

    public override MsxCartridgeType Type => MsxCartridgeType.Ascii16;

    public override byte Read(ushort address)
    {
        if (address is < 0x4000 or >= 0xC000) return 0xFF;
        return Rom[banks[(address - 0x4000) / Bank] * Bank + (address - 0x4000) % Bank];
    }

    public override void Write(ushort address, byte value)
    {
        if (address is >= 0x6000 and < 0x7000)
            banks[0] = value % (Rom.Length / Bank);
        else if (address is >= 0x7000 and < 0x8000)
            banks[1] = value % (Rom.Length / Bank);
    }

    public override void Reset() => Array.Fill(banks, 0);
}

internal sealed class Konami4Cartridge : MsxRomCartridge
{
    private readonly int[] banks = new int[4];

    public Konami4Cartridge(byte[] rom, string name) : base(rom, name)
    {
        if (rom.Length < 32 * 1024 || rom.Length % BankSize != 0)
            throw new ArgumentException("Konami4 cartridge ROM must be at least 32 KiB and a multiple of 8 KiB.", nameof(rom));

        Reset();
    }

    public override MsxCartridgeType Type => MsxCartridgeType.Konami4;

    public override byte Read(ushort address)
    {
        if (address is < 0x4000 or >= 0xC000) return 0xFF;
        return Rom[banks[(address - 0x4000) / BankSize] * BankSize + (address - 0x4000) % BankSize];
    }

    public override void Write(ushort address, byte value)
    {
        if (address is >= 0x6000 and < 0x8000)
            banks[1] = Bank(value);
        else if (address is >= 0x8000 and < 0xA000)
            banks[2] = Bank(value);
        else if (address is >= 0xA000 and < 0xC000)
            banks[3] = Bank(value);
    }

    public override void Reset()
    {
        for (var window = 0; window < banks.Length; window++)
            banks[window] = window;
    }

    private int Bank(byte value) => value % (Rom.Length / BankSize);
}

internal sealed class Konami5Cartridge : MsxRomCartridge
{
    private readonly int[] banks = new int[4];
    private readonly byte[] scc = new byte[0x800];
    private bool sccEnabled;

    public Konami5Cartridge(byte[] rom, string name) : base(rom, name)
    {
        if (rom.Length < 32 * 1024 || rom.Length % BankSize != 0)
            throw new ArgumentException("Konami5 cartridge ROM must be at least 32 KiB and a multiple of 8 KiB.", nameof(rom));

        Reset();
    }

    public override MsxCartridgeType Type => MsxCartridgeType.Konami5;

    public override byte Read(ushort address)
    {
        if (sccEnabled && address is >= 0x9800 and < 0xA000)
            return scc[address - 0x9800];
        if (address is < 0x4000 or >= 0xC000) return 0xFF;
        return Rom[banks[(address - 0x4000) / BankSize] * BankSize + (address - 0x4000) % BankSize];
    }

    public override void Write(ushort address, byte value)
    {
        if (sccEnabled && address is >= 0x9800 and < 0xA000)
        {
            scc[address - 0x9800] = value;
            return;
        }

        if (address is >= 0x5000 and < 0x6000)
            banks[0] = Bank(value);
        else if (address is >= 0x7000 and < 0x8000)
            banks[1] = Bank(value);
        else if (address is >= 0x9000 and < 0x9800)
        {
            banks[2] = Bank(value);
            sccEnabled = value == 0x3F;
        }
        else if (address is >= 0xB000 and < 0xC000)
            banks[3] = Bank(value);
    }

    public override void Reset()
    {
        for (var window = 0; window < banks.Length; window++)
            banks[window] = window;
        sccEnabled = false;
        Array.Clear(scc);
    }

    private int Bank(byte value) => value % (Rom.Length / BankSize);
}
