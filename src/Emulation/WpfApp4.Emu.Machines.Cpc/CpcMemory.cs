namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// Pamięć CPC: RAM 64 KB (464) albo 128 KB (6128, osiem bloków po 16 KB), dolny ROM (OS), górny ROM (BASIC = 0, AMSDOS = 7).
/// Port z personal-003 (<c>Cpc6128MemoryBus</c>): mapowanie banków liczone tylko przy zmianie konfiguracji, nie przy każdym dostępie.
/// Zapis zawsze trafia do RAM pod spodem, także gdy ROM jest nałożony.
/// </summary>
public sealed class CpcMemory(byte[] rom32k, int ramKb, byte[]? amsdos = null)
{
    private const int BlockSize = 0x4000;
    private static readonly int[][] BankMappings =
    [
        [0, 1, 2, 3], [0, 1, 2, 7], [4, 5, 6, 7], [0, 3, 2, 7],
        [0, 4, 2, 3], [0, 5, 2, 3], [0, 6, 2, 3], [0, 7, 2, 3],
    ];

    private readonly byte[] _rom = ValidateRom(rom32k);
    private readonly byte[] _basic = ValidateRom(rom32k).AsSpan(0x4000, 0x4000).ToArray();
    private readonly byte[]? _amsdos = ValidateAmsdos(amsdos);
    private readonly byte[] _ram = new byte[RamBytes(ramKb)];
    private readonly bool _banked = ramKb == 128;
    private int[] _banks = BankMappings[0];

    public bool LowerRomEnabled { get; set; } = true;
    public bool UpperRomEnabled { get; set; } = true;
    public byte UpperRom { get; set; }
    public byte[] Ram => _ram;

    /// <summary>Bity 0–2 konfiguracji banków 6128 (port 7FC0); 0 po resecie i w 464.</summary>
    public int RamConfiguration { get; private set; }
    public ReadOnlySpan<byte> Font => _rom.AsSpan(0x3800, 0x800);

    /// <summary>Konfiguracja banków 6128 (bity 0–2 wartości z portu 7FC0). Bez efektu w 464.</summary>
    public void SetRamConfiguration(int value)
    {
        if (!_banked) return;
        RamConfiguration = value & 7;
        _banks = BankMappings[RamConfiguration];
    }

    public byte Read(ushort address)
    {
        if (address < 0x4000 && LowerRomEnabled) return _rom[address];
        if (address >= 0xC000 && UpperRomEnabled) return UpperRomImage()[address - 0xC000];
        return _ram[PhysicalAddress(address)];
    }

    public void Write(ushort address, byte value) => _ram[PhysicalAddress(address)] = value;

    /// <summary>Gate Array czyta obraz zawsze z pierwszych 64 KB, niezależnie od konfiguracji CPU.</summary>
    public byte ReadVideo(ushort address) => _ram[address];

    public void Reset()
    {
        Array.Clear(_ram);
        LowerRomEnabled = true;
        UpperRomEnabled = true;
        UpperRom = 0;
        RamConfiguration = 0;
        _banks = BankMappings[0];
    }

    // Numery innych górnych ROM-ów (ekspansje) nieobsługiwane: wybór nieznanego numeru = BASIC.
    private byte[] UpperRomImage() => UpperRom == 7 && _amsdos is not null ? _amsdos : _basic;

    private int PhysicalAddress(ushort address) => _banks[address >> 14] * BlockSize + (address & 0x3FFF);

    private static byte[] ValidateRom(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 0x8000) throw new ArgumentException("ROM CPC musi mieć dokładnie 32 KB (OS + BASIC).", nameof(rom));
        return rom;
    }

    private static byte[]? ValidateAmsdos(byte[]? amsdos)
    {
        if (amsdos is not null && amsdos.Length != 0x4000) throw new ArgumentException("ROM AMSDOS musi mieć dokładnie 16 KB.", nameof(amsdos));
        return amsdos;
    }

    private static int RamBytes(int ramKb) => ramKb switch
    {
        64 or 128 => ramKb * 1024,
        _ => throw new ArgumentOutOfRangeException(nameof(ramKb), ramKb, "CPC ma 64 albo 128 KB RAM."),
    };
}
