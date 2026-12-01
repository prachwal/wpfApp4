using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Serializable snapshot of ZX Spectrum RAM banks and paging state.</summary>
public sealed record ZxMemoryStateSnapshot(
    byte[][] RamBanks,
    int RamPage,
    int ScreenBank,
    int RomBank,
    bool PagingLocked,
    bool SpecialMode,
    int SpecialConfig,
    byte Last7FFD,
    byte Last1FFD,
    byte TimexHsr = 0,
    bool TimexExrom = false);

/// <summary>
/// Hot-path ZX Spectrum memory map using a 4-slot 16 KB page table for zero-branch reads and writes.
/// Supports 16K/48K (1 ROM + 1 or 3 RAM banks), 128K/+2 (2 ROM + 8 RAM banks), and +2A/+3 (4 ROM + 8 RAM banks + special all-RAM mode).
/// </summary>
public sealed class ZxMemory
{
    public const int BankSize = 0x4000;

    /// <summary>What the 16K reads above $7FFF: nothing is there (Fuse spec16.c fills it with $FF).</summary>
    private static readonly byte[] NoMemory = CreateNoMemory();

    private static byte[] CreateNoMemory()
    {
        byte[] page = new byte[BankSize];
        Array.Fill(page, (byte)0xFF);
        return page;
    }

    private static readonly int[][] SpecialMaps =
    [
        [0, 1, 2, 3],
        [4, 5, 6, 7],
        [4, 5, 6, 3],
        [4, 7, 6, 3],
    ];

    private readonly ZxSpectrumModel _model;
    private readonly byte[][] _romBanks;
    private readonly byte[][] _ramBanks;
    private readonly byte[][] _readPages = new byte[4][];
    private readonly byte[]?[] _writePages = new byte[]?[4];

    public ZxMemory(ZxSpectrumModel model, byte[] romBytes)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(romBytes);
        if (romBytes.Length != model.RomSizeBytes)
        {
            throw new ArgumentException(
                $"ROM size mismatch for {model.DisplayName}: expected {model.RomSizeBytes} bytes, got {romBytes.Length}.",
                nameof(romBytes));
        }

        _model = model;
        int romBankCount = model.RomSizeBytes / BankSize;
        _romBanks = new byte[romBankCount][];
        for (int i = 0; i < romBankCount; i++)
        {
            _romBanks[i] = new byte[BankSize];
            romBytes.AsSpan(i * BankSize, BankSize).CopyTo(_romBanks[i]);
        }

        if (romBytes.Length % BankSize != 0)
        {
            // The TS2068 keeps an extra 8 KB EXROM after its 16 KB home ROM.
            _exrom = romBytes.AsSpan(romBankCount * BankSize).ToArray();
        }

        int ramBankCount = model.RamBankCount;
        _ramBanks = new byte[ramBankCount][];
        for (int i = 0; i < ramBankCount; i++)
        {
            _ramBanks[i] = new byte[BankSize];
        }

        Reset();
    }

    public int RamPage { get; private set; }

    public int ScreenBank { get; private set; }

    public int RomBank { get; private set; }

    public bool PagingLocked { get; private set; }

    public bool SpecialMode { get; private set; }

    public int SpecialConfig { get; private set; }

    public byte Last7FFD { get; private set; }

    public byte Last1FFD { get; private set; }

    public int RamBankCount => _ramBanks.Length;

    private byte[]? _shadowRom;

    private const int ChunkSize = 0x2000;
    private readonly byte[]? _exrom;

    /// <summary>Timex port $F4: one bit per 8 KB chunk that comes from the DOCK or the EXROM instead of home.</summary>
    public byte TimexHsr { get; set; }

    /// <summary>Bit 7 of Timex port $FF: those chunks come from the EXROM, otherwise from the DOCK.</summary>
    public bool TimexExrom { get; set; }

    // ponytail: no DOCK cartridges (.dck) yet, so that bank reads as empty.
    private byte ReadHorizontal(ushort address) =>
        TimexExrom && _exrom is not null ? _exrom[address & (ChunkSize - 1)] : (byte)0xFF;

    private bool IsHorizontal(ushort address) => TimexHsr != 0 && (TimexHsr & (1 << (address >> 13))) != 0;

    /// <summary>A peripheral's 16 KB ROM that replaces $0000-$3FFF while set (ZX Interface 1).</summary>
    internal void SetShadowRom(byte[]? rom16K)
    {
        _shadowRom = rom16K;
        RebuildPageMap();
    }

    // The Spectranet's own memory over $0000-$3FFF while it is paged in: 4 KB pages, flash and network registers.
    private ZxSpectranet? _lowOverlay;

    internal void SetLowOverlay(ZxSpectranet? overlay) => _lowOverlay = overlay;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(ushort address) =>
        _lowOverlay is not null && address < BankSize ? _lowOverlay.Read(address)
        : IsHorizontal(address) ? ReadHorizontal(address) : _readPages[address >> 14][address & 0x3FFF];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(ushort address, byte value)
    {
        if (_lowOverlay is not null && address < BankSize)
        {
            _lowOverlay.Write(address, value);
            return;
        }

        byte[]? page = _writePages[address >> 14];
        if (page is not null && !IsHorizontal(address))
        {
            page[address & 0x3FFF] = value;
        }
    }

    public void WritePaging128(byte value)
    {
        if (!_model.Has128Paging || PagingLocked)
        {
            return;
        }

        Last7FFD = value;
        RamPage = value & 7;
        ScreenBank = (value & 8) == 0 ? 5 : 7;
        RomBank = (RomBank & 2) | ((value >> 4) & 1);
        PagingLocked = (value & 0x20) != 0;
        RebuildPageMap();
    }

    public void WriteSpecialPlus3(byte value)
    {
        if (!_model.HasPlus3SpecialPaging || PagingLocked)
        {
            return;
        }

        Last1FFD = value;
        SpecialMode = (value & 1) != 0;
        SpecialConfig = (value >> 1) & 3;
        RomBank = (RomBank & 1) | ((value >> 1) & 2);
        RebuildPageMap();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<byte> GetScreenBankSpan() => _ramBanks[ScreenBank];

    public ReadOnlySpan<byte> GetRamBank(int bank)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bank);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(bank, _ramBanks.Length);
        return _ramBanks[bank];
    }

    public void CopyToRamBank(int bank, ReadOnlySpan<byte> data)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bank);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(bank, _ramBanks.Length);
        if (data.Length != BankSize)
        {
            throw new ArgumentException($"RAM bank payload must be {BankSize} bytes, got {data.Length}.", nameof(data));
        }

        data.CopyTo(_ramBanks[bank]);
    }

    public void RestorePaging(byte port7FFD, byte port1FFD = 0)
    {
        RamPage = 0;
        ScreenBank = _model.Has128Paging ? 5 : 0;
        RomBank = 0;
        PagingLocked = false;
        SpecialMode = false;
        SpecialConfig = 0;
        Last7FFD = 0;
        Last1FFD = 0;

        if (_model.HasPlus3SpecialPaging)
        {
            WriteSpecialPlus3(port1FFD);
        }

        if (_model.Has128Paging)
        {
            WritePaging128(port7FFD);
        }
        else
        {
            RebuildPageMap();
        }
    }

    public ZxMemoryStateSnapshot CaptureState()
    {
        byte[][] banks = new byte[_ramBanks.Length][];
        for (int i = 0; i < _ramBanks.Length; i++)
        {
            banks[i] = (byte[])_ramBanks[i].Clone();
        }

        return new ZxMemoryStateSnapshot(
            banks,
            RamPage,
            ScreenBank,
            RomBank,
            PagingLocked,
            SpecialMode,
            SpecialConfig,
            Last7FFD,
            Last1FFD,
            TimexHsr,
            TimexExrom);
    }

    public void RestoreState(ZxMemoryStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.RamBanks is null || snapshot.RamBanks.Length != _ramBanks.Length)
        {
            throw new InvalidDataException(
                $"RAM bank count mismatch for {_model.DisplayName}: expected {_ramBanks.Length}, got {snapshot.RamBanks?.Length ?? 0}.");
        }

        for (int i = 0; i < _ramBanks.Length; i++)
        {
            byte[] bank = snapshot.RamBanks[i];
            if (bank is null || bank.Length != BankSize)
            {
                throw new InvalidDataException($"RAM bank {i} must be {BankSize} bytes.");
            }

            Array.Copy(bank, _ramBanks[i], BankSize);
        }

        RamPage = Math.Clamp(snapshot.RamPage, 0, _ramBanks.Length - 1);
        ScreenBank = Math.Clamp(snapshot.ScreenBank, 0, _ramBanks.Length - 1);
        RomBank = Math.Clamp(snapshot.RomBank, 0, _romBanks.Length - 1);
        PagingLocked = _model.Has128Paging && snapshot.PagingLocked;
        SpecialMode = _model.HasPlus3SpecialPaging && snapshot.SpecialMode;
        SpecialConfig = snapshot.SpecialConfig & 3;
        Last7FFD = snapshot.Last7FFD;
        Last1FFD = snapshot.Last1FFD;
        TimexHsr = snapshot.TimexHsr;
        TimexExrom = snapshot.TimexExrom;
        RebuildPageMap();
    }

    public void Reset()
    {
        for (int i = 0; i < _ramBanks.Length; i++)
        {
            Array.Clear(_ramBanks[i]);
        }

        RamPage = 0;
        ScreenBank = _model.Has128Paging ? 5 : 0;
        RomBank = 0;
        PagingLocked = false;
        SpecialMode = false;
        SpecialConfig = 0;
        Last7FFD = 0;
        Last1FFD = 0;
        TimexHsr = 0;
        TimexExrom = false;
        RebuildPageMap();
    }

    private void RebuildPageMap()
    {
        RebuildModelPageMap();
        if (_shadowRom is not null)
        {
            _readPages[0] = _shadowRom;
            _writePages[0] = null;
        }
    }

    private void RebuildModelPageMap()
    {
        if (!_model.Has128Paging)
        {
            _readPages[0] = _romBanks[0];
            _writePages[0] = null;
            _readPages[1] = _ramBanks[0];
            _writePages[1] = _ramBanks[0];
            for (int slot = 2; slot < 4; slot++)
            {
                bool fitted = _ramBanks.Length >= slot;
                _readPages[slot] = fitted ? _ramBanks[slot - 1] : NoMemory;
                _writePages[slot] = fitted ? _ramBanks[slot - 1] : null;
            }

            return;
        }

        if (_model.HasPlus3SpecialPaging && SpecialMode)
        {
            int[] map = SpecialMaps[SpecialConfig];
            for (int slot = 0; slot < 4; slot++)
            {
                byte[] bank = _ramBanks[map[slot]];
                _readPages[slot] = bank;
                _writePages[slot] = bank;
            }

            return;
        }

        int romIndex = RomBank & (_romBanks.Length - 1);
        _readPages[0] = _romBanks[romIndex];
        _writePages[0] = null;
        _readPages[1] = _ramBanks[5];
        _writePages[1] = _ramBanks[5];
        _readPages[2] = _ramBanks[2];
        _writePages[2] = _ramBanks[2];
        _readPages[3] = _ramBanks[RamPage];
        _writePages[3] = _ramBanks[RamPage];
    }
}
