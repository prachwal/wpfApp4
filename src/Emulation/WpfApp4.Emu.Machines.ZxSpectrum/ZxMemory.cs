using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// Hot-path ZX Spectrum memory map using a 4-slot 16 KB page table for zero-branch reads and writes.
/// Supports 48K (1 ROM + 3 RAM banks), 128K/+2 (2 ROM + 8 RAM banks), and +3 (4 ROM + 8 RAM banks + special all-RAM mode).
/// </summary>
public sealed class ZxMemory
{
    public const int BankSize = 0x4000;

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

        int ramBankCount = model.Has128Paging ? 8 : 3;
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(ushort address) => _readPages[address >> 14][address & 0x3FFF];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(ushort address, byte value)
    {
        byte[]? page = _writePages[address >> 14];
        if (page is not null)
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
        RebuildPageMap();
    }

    private void RebuildPageMap()
    {
        if (!_model.Has128Paging)
        {
            _readPages[0] = _romBanks[0];
            _writePages[0] = null;
            _readPages[1] = _ramBanks[0];
            _writePages[1] = _ramBanks[0];
            _readPages[2] = _ramBanks[1];
            _writePages[2] = _ramBanks[1];
            _readPages[3] = _ramBanks[2];
            _writePages[3] = _ramBanks[2];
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
