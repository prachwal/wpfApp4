namespace WpfApp4.Emu.Machines.Cpc;

// perf-reviewed 2026-12-02: CPC 6128 +65%, 317 FPS (commit 80f5d4f, liczba dla całej maszyny).
/// <summary>
/// Pamięć CPC: RAM 64 KB (464) albo 128 KB (6128, osiem bloków po 16 KB), dolny ROM (OS), górny ROM (BASIC = 0, AMSDOS = 7).
/// Port z personal-003 (<c>Cpc6128MemoryBus</c>): mapowanie banków liczone tylko przy zmianie konfiguracji, nie przy każdym dostępie.
/// Zapis zawsze trafia do RAM pod spodem, także gdy ROM jest nałożony.
/// </summary>
public sealed class CpcMemory
{
    private const int BlockSize = 0x4000;
    private static readonly int[][] BankMappings =
    [
        [0, 1, 2, 3], [0, 1, 2, 7], [4, 5, 6, 7], [0, 3, 2, 7],
        [0, 4, 2, 3], [0, 5, 2, 3], [0, 6, 2, 3], [0, 7, 2, 3],
    ];

    private readonly byte[] _rom;
    private readonly byte[] _basic;
    private readonly byte[]? _amsdos;
    private readonly byte[] _ram;
    private readonly bool _banked;
    private readonly byte[][] _readSlots = new byte[4][];
    private readonly int[] _readOffsets = new int[4];
    private readonly int[] _writeOffsets = new int[4];
    private int[] _banks = BankMappings[0];
    private bool _lowerRomEnabled = true;
    private bool _upperRomEnabled = true;
    private byte _upperRom;

    public CpcMemory(byte[] rom32k, int ramKb, byte[]? amsdos = null)
    {
        _rom = ValidateRom(rom32k);
        _basic = _rom.AsSpan(0x4000, 0x4000).ToArray();
        _amsdos = ValidateAmsdos(amsdos);
        _ram = new byte[RamBytes(ramKb)];
        _banked = ramKb == 128;
        RebuildSlots();
    }

    public bool LowerRomEnabled
    {
        get => _lowerRomEnabled;
        set
        {
            if (_lowerRomEnabled == value) return;
            _lowerRomEnabled = value;
            RebuildSlots();
        }
    }

    public bool UpperRomEnabled
    {
        get => _upperRomEnabled;
        set
        {
            if (_upperRomEnabled == value) return;
            _upperRomEnabled = value;
            RebuildSlots();
        }
    }

    public byte UpperRom
    {
        get => _upperRom;
        set
        {
            if (_upperRom == value) return;
            _upperRom = value;
            if (_upperRomEnabled) RebuildSlots();
        }
    }

    public byte[] Ram => _ram;

    /// <summary>Bity 0–2 konfiguracji banków 6128 (port 7FC0); 0 po resecie i w 464.</summary>
    public int RamConfiguration { get; private set; }
    public ReadOnlySpan<byte> Font => _rom.AsSpan(0x3800, 0x800);

    /// <summary>Konfiguracja banków 6128 (bity 0–2 wartości z portu 7FC0). Bez efektu w 464.</summary>
    public void SetRamConfiguration(int value)
    {
        if (!_banked) return;
        var config = value & 7;
        if (RamConfiguration == config) return;
        RamConfiguration = config;
        _banks = BankMappings[config];
        RebuildSlots();
    }

    public byte Read(ushort address)
    {
        var slot = address >> 14;
        return _readSlots[slot][_readOffsets[slot] + (address & 0x3FFF)];
    }

    public void Write(ushort address, byte value) => _ram[_writeOffsets[address >> 14] + (address & 0x3FFF)] = value;

    /// <summary>Gate Array czyta obraz zawsze z pierwszych 64 KB, niezależnie od konfiguracji CPU.</summary>
    public byte ReadVideo(ushort address) => _ram[address];

    public void Reset()
    {
        Array.Clear(_ram);
        _lowerRomEnabled = true;
        _upperRomEnabled = true;
        _upperRom = 0;
        RamConfiguration = 0;
        _banks = BankMappings[0];
        RebuildSlots();
    }

    public CpcMemoryState CaptureState() => new(
        (byte[])_ram.Clone(),
        RamConfiguration,
        _lowerRomEnabled,
        _upperRomEnabled,
        _upperRom);

    public void RestoreState(CpcMemoryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Ram is null || state.Ram.Length != _ram.Length)
        {
            throw new ArgumentException($"CPC RAM snapshot length ({state.Ram?.Length ?? 0}) does not match machine RAM ({_ram.Length}).", nameof(state));
        }

        state.Ram.AsSpan().CopyTo(_ram);
        _lowerRomEnabled = state.LowerRomEnabled;
        _upperRomEnabled = state.UpperRomEnabled;
        _upperRom = state.UpperRom;
        if (_banked)
        {
            var config = state.RamConfiguration & 7;
            RamConfiguration = config;
            _banks = BankMappings[config];
        }
        else
        {
            RamConfiguration = 0;
            _banks = BankMappings[0];
        }

        RebuildSlots();
    }

    private void RebuildSlots()
    {
        for (var slot = 0; slot < 4; slot++)
        {
            var bankOffset = _banks[slot] * BlockSize;
            _writeOffsets[slot] = bankOffset;
            _readSlots[slot] = _ram;
            _readOffsets[slot] = bankOffset;
        }
        if (_lowerRomEnabled)
        {
            _readSlots[0] = _rom;
            _readOffsets[0] = 0;
        }
        if (_upperRomEnabled)
        {
            _readSlots[3] = UpperRomImage();
            _readOffsets[3] = 0;
        }
    }

    // Numery innych górnych ROM-ów (ekspansje) nieobsługiwane: wybór nieznanego numeru = BASIC.
    private byte[] UpperRomImage() => _upperRom == 7 && _amsdos is not null ? _amsdos : _basic;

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

public sealed record CpcMemoryState(
    byte[] Ram,
    int RamConfiguration,
    bool LowerRomEnabled,
    bool UpperRomEnabled,
    byte UpperRom);
