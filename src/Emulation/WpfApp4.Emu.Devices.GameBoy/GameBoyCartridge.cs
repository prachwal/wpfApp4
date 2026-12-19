using System.Buffers.Binary;

namespace WpfApp4.Emu.Devices.GameBoy;

public enum GameBoyMapper : byte
{
    RomOnly,
    Mbc1,
    Mbc2,
    Mbc3,
    Mbc5
}

/// <summary>DMG cartridge ROM/RAM mapping for ROM-only and MBC1/2/3/5 Game Paks.</summary>
public sealed class GameBoyCartridge
{
    private const int SnapshotHeaderLength = 34;
    private const int BatteryHeaderLength = 26;
    private const byte StateVersion = 1;
    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly int _romBanks;
    private readonly byte _type;
    private readonly bool _mbc1Multicart;
    private bool _ramEnabled;
    private byte _romBankLow = 1;
    private byte _bankHigh;
    private byte _bankMode;
    private byte _mbc3Select;
    private byte _mbc5RomHigh;
    private byte _mbc5RamBank;
    private byte _rtcSeconds, _rtcMinutes, _rtcHours;
    private ushort _rtcDays;
    private byte _rtcLatch;
    private byte _latchedSeconds, _latchedMinutes, _latchedHours;
    private ushort _latchedDays;
    private bool _rtcHalted, _rtcCarry, _hasRtcLatch, _latchedHalted, _latchedCarry;
    private long _rtcCycles;

    public GameBoyCartridge(ReadOnlySpan<byte> image)
    {
        if (image.Length < 0x150) throw new ArgumentException("Obraz Game Boya jest krótszy niż nagłówek kartridża.", nameof(image));
        _type = image[0x147];
        Mapper = _type switch
        {
            0x00 or 0x08 or 0x09 => GameBoyMapper.RomOnly,
            >= 0x01 and <= 0x03 => GameBoyMapper.Mbc1,
            0x05 or 0x06 => GameBoyMapper.Mbc2,
            >= 0x0F and <= 0x13 => GameBoyMapper.Mbc3,
            >= 0x19 and <= 0x1E => GameBoyMapper.Mbc5,
            _ => throw new NotSupportedException($"Nieobsługiwany typ kartridża Game Boy: 0x{_type:X2}.")
        };

        var declaredRomLength = DecodeRomLength(image[0x148]);
        if (declaredRomLength > 8 * 1024 * 1024) throw new NotSupportedException("Obraz ROM przekracza obsługiwane 8 MiB.");
        if (image.Length < declaredRomLength) throw new ArgumentException("Obraz ROM jest krótszy niż rozmiar zadeklarowany w nagłówku.", nameof(image));
        _rom = image[..declaredRomLength].ToArray();
        _romBanks = declaredRomLength / 0x4000;
        _mbc1Multicart = Mapper == GameBoyMapper.Mbc1 && IsMbc1Multicart(_rom);

        var declaredRamLength = Mapper == GameBoyMapper.Mbc2 ? 512 : DecodeRamLength(image[0x149]);
        if (declaredRamLength > 128 * 1024) throw new NotSupportedException("Obraz RAM przekracza obsługiwane 128 KiB.");
        _ram = new byte[declaredRamLength];
        _ramEnabled = _type is 0x08 or 0x09;
        HasBattery = _type is 0x03 or 0x06 or 0x09 or 0x0F or 0x10 or 0x13 or 0x1B or 0x1E;
        HasRtc = _type is 0x0F or 0x10;
    }

    public GameBoyMapper Mapper { get; }
    public int RomSize => _rom.Length;
    public int RamSize => _ram.Length;
    public bool HasBattery { get; }
    public bool HasRtc { get; }
    public bool RumbleActive { get; private set; }
    public bool HasRumble => _type is >= 0x1C and <= 0x1E;
    public string Title
    {
        get
        {
            var title = _rom.AsSpan(0x134, 16);
            var end = title.IndexOf((byte)0);
            return System.Text.Encoding.ASCII.GetString(end < 0 ? title : title[..end]).Trim();
        }
    }

    public byte Read(ushort address)
    {
        if (address < 0x4000)
        {
            var bank = Mapper == GameBoyMapper.Mbc1 && _bankMode != 0 ? (_bankHigh << (_mbc1Multicart ? 4 : 5)) : 0;
            return ReadRomBank(bank, address & 0x3FFF);
        }
        if (address < 0x8000)
        {
            var bank = SelectedRomBank();
            return ReadRomBank(bank, address & 0x3FFF);
        }
        if (address is < 0xA000 or > 0xBFFF) throw new ArgumentOutOfRangeException(nameof(address));
        if (!_ramEnabled) return 0xFF;
        if (Mapper == GameBoyMapper.Mbc3 && _mbc3Select > 3 && !(HasRtc && _mbc3Select is >= 0x08 and <= 0x0C)) return 0xFF;
        if (Mapper == GameBoyMapper.Mbc3 && HasRtc && _mbc3Select is >= 0x08 and <= 0x0C)
            return ReadRtc(_mbc3Select);
        if (_ram.Length == 0) return 0xFF;
        if (!TryRamIndex(address, out var index)) return 0xFF;
        return Mapper == GameBoyMapper.Mbc2 ? (byte)(0xF0 | (_ram[index] & 0x0F)) : _ram[index];
    }

    public void Write(ushort address, byte value)
    {
        // MBC2 decodes A8 throughout $0000-$3FFF.
        if (Mapper == GameBoyMapper.Mbc2 && address < 0x4000)
        {
            if ((address & 0x0100) == 0) _ramEnabled = (value & 0x0F) == 0x0A;
            else _romBankLow = (byte)(value & 0x0F);
            return;
        }
        if (address < 0x2000)
        {
            if (Mapper != GameBoyMapper.RomOnly) _ramEnabled = (value & 0x0F) == 0x0A;
            return;
        }
        if (address < 0x4000)
        {
            switch (Mapper)
            {
                case GameBoyMapper.Mbc1:
                    _romBankLow = (byte)(value & 0x1F); // one register across $2000-$3FFF (only MBC5 splits it)
                    break;
                case GameBoyMapper.Mbc3:
                    _romBankLow = (byte)(value & 0x7F);
                    break;
                case GameBoyMapper.Mbc5:
                    if (address < 0x3000) _romBankLow = value;
                    else _mbc5RomHigh = (byte)(value & 1);
                    break;
            }
            return;
        }
        if (address < 0x6000)
        {
            switch (Mapper)
            {
                case GameBoyMapper.Mbc1: _bankHigh = (byte)(value & 3); break;
                case GameBoyMapper.Mbc3: _mbc3Select = value; break;
                case GameBoyMapper.Mbc5:
                    RumbleActive = _type is >= 0x1C and <= 0x1E && (value & 8) != 0;
                    _mbc5RamBank = (byte)(value & (_type is >= 0x1C and <= 0x1E ? 7 : 0x0F));
                    break;
            }
            return;
        }
        if (address < 0x8000)
        {
            if (Mapper == GameBoyMapper.Mbc1) _bankMode = (byte)(value & 1);
            else if (Mapper == GameBoyMapper.Mbc3 && HasRtc)
            {
                if (_rtcLatch == 0 && value == 1)
                {
                    _latchedSeconds = _rtcSeconds;
                    _latchedMinutes = _rtcMinutes;
                    _latchedHours = _rtcHours;
                    _latchedDays = _rtcDays;
                    _latchedHalted = _rtcHalted;
                    _latchedCarry = _rtcCarry;
                    _hasRtcLatch = true;
                }
                _rtcLatch = value;
            }
            return;
        }
        if (address < 0xA000 || address > 0xBFFF || !_ramEnabled) return;
        if (Mapper == GameBoyMapper.Mbc3 && HasRtc && _mbc3Select is >= 0x08 and <= 0x0C)
        {
            WriteRtc(_mbc3Select, value);
            return;
        }
        if (Mapper == GameBoyMapper.Mbc3 && _mbc3Select > 3) return;
        if (_ram.Length == 0) return;
        if (!TryRamIndex(address, out var index)) return;
        _ram[index] = Mapper == GameBoyMapper.Mbc2 ? (byte)(value & 0x0F) : value;
    }

    public void TickRtc(long cpuTCycles = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cpuTCycles);
        if (!HasRtc || _rtcHalted) return;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cpuTCycles, long.MaxValue - _rtcCycles);
        var totalTicks = _rtcCycles + cpuTCycles;
        var elapsedSeconds = totalTicks / 4_194_304;
        _rtcCycles = totalTicks % 4_194_304;
        if (elapsedSeconds == 0) return;
        var minutes = AdvanceRtcCounter(ref _rtcSeconds, elapsedSeconds, 60, 63);
        var hours = AdvanceRtcCounter(ref _rtcMinutes, minutes, 60, 63);
        var dayCarry = AdvanceRtcCounter(ref _rtcHours, hours, 24, 31);
        var days = _rtcDays + dayCarry;
        if (days > 511) _rtcCarry = true;
        _rtcDays = (ushort)(days & 0x1FF);
    }

    // Out-of-range values count to the physical bit limit and wrap without a carry.
    // https://github.com/aaaaaa123456789/rtc3test/blob/master/tests.md
    private static long AdvanceRtcCounter(ref byte value, long ticks, int period, int mask)
    {
        if (value >= period)
        {
            int untilWrap = mask + 1 - value;
            if (ticks < untilWrap)
            {
                value = (byte)(value + ticks);
                return 0;
            }
            ticks -= untilWrap;
            value = 0;
        }
        long carry = ticks / period;
        int remainder = (int)(ticks % period) + value;
        if (remainder >= period) { remainder -= period; carry++; }
        value = (byte)remainder;
        return carry;
    }

    public byte[] CopyRam() => (byte[])_ram.Clone();

    public void LoadRam(ReadOnlySpan<byte> ram)
    {
        if (ram.Length != _ram.Length)
            throw new ArgumentException("Dane RAM kartridża mają nieprawidłową długość.", nameof(ram));
        ram.CopyTo(_ram);
    }

    /// <summary>Captures mapper registers, RAM and RTC state for a machine save state.</summary>
    public byte[] CaptureState()
    {
        var state = new byte[SnapshotHeaderLength + _ram.Length];
        WriteHeader(state, "GBCR"u8);
        state[5] = (byte)Mapper;
        state[6] = (byte)((_ramEnabled ? 1 : 0) | (_bankMode != 0 ? 2 : 0) | (RumbleActive ? 4 : 0)
            | (_rtcHalted ? 8 : 0) | (_rtcCarry ? 16 : 0) | (_hasRtcLatch ? 32 : 0));
        state[7] = _romBankLow;
        state[8] = _bankHigh;
        state[9] = _bankMode;
        state[10] = _mbc3Select;
        state[11] = _mbc5RomHigh;
        state[12] = _mbc5RamBank;
        state[13] = _rtcLatch;
        state[14] = _rtcSeconds; state[15] = _rtcMinutes; state[16] = _rtcHours;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(17), _rtcDays);
        state[19] = _latchedSeconds; state[20] = _latchedMinutes; state[21] = _latchedHours;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(22), _latchedDays);
        state[24] = (byte)((_latchedHalted ? 1 : 0) | (_latchedCarry ? 2 : 0));
        BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(26), checked((int)_rtcCycles));
        BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(30), _ram.Length);
        _ram.CopyTo(state, SnapshotHeaderLength);
        return state;
    }

    public void RestoreState(ReadOnlySpan<byte> state)
    {
        if (state.Length < SnapshotHeaderLength || !HasMagic(state, "GBCR"u8) || state[4] != StateVersion
            || state[5] != (byte)Mapper || (state[6] & 0xC0) != 0 || state[9] > 1
            || state[11] > 1 || state[12] > (HasRumble ? 7 : 15)
            || state[8] > 3 || (Mapper == GameBoyMapper.Mbc1 && state[7] > 0x1F)
            || (Mapper == GameBoyMapper.Mbc2 && state[7] > 0x0F) || (Mapper == GameBoyMapper.Mbc3 && state[7] > 0x7F)
            || state[14] > 63 || state[15] > 63 || state[16] > 31
            || state[19] > 63 || state[20] > 63 || state[21] > 31 || (state[24] & 0xFC) != 0 || state[25] != 0)
            throw new ArgumentException("Nieprawidłowy stan kartridża Game Boy.", nameof(state));

        var days = BinaryPrimitives.ReadUInt16LittleEndian(state[17..]);
        var latchedDays = BinaryPrimitives.ReadUInt16LittleEndian(state[22..]);
        var rtcCycles = BinaryPrimitives.ReadInt32LittleEndian(state[26..]);
        var ramLength = BinaryPrimitives.ReadInt32LittleEndian(state[30..]);
        if (days > 0x1FF || latchedDays > 0x1FF || rtcCycles is < 0 or >= 4_194_304
            || ramLength != _ram.Length || state.Length != SnapshotHeaderLength + _ram.Length
            || (Mapper != GameBoyMapper.Mbc1 && state[9] != 0)
            || (!HasRumble && (state[6] & 4) != 0)
            || (Mapper != GameBoyMapper.Mbc3 && ((state[6] & 0x38) != 0 || state[10] != 0 || state[13] != 0 || state[24] != 0 || rtcCycles != 0))
            || (Mapper != GameBoyMapper.Mbc5 && ((state[6] & 4) != 0 || state[11] != 0 || state[12] != 0)))
            throw new ArgumentException("Nieprawidłowy stan kartridża Game Boy.", nameof(state));

        _ramEnabled = (state[6] & 1) != 0;
        _bankMode = state[9];
        _romBankLow = state[7];
        _bankHigh = state[8];
        _mbc3Select = state[10];
        _mbc5RomHigh = state[11];
        _mbc5RamBank = state[12];
        _rtcLatch = state[13];
        _rtcSeconds = state[14]; _rtcMinutes = state[15]; _rtcHours = state[16]; _rtcDays = days;
        _latchedSeconds = state[19]; _latchedMinutes = state[20]; _latchedHours = state[21]; _latchedDays = latchedDays;
        _rtcHalted = (state[6] & 8) != 0; _rtcCarry = (state[6] & 16) != 0; _hasRtcLatch = (state[6] & 32) != 0;
        _latchedHalted = (state[24] & 1) != 0; _latchedCarry = (state[24] & 2) != 0;
        RumbleActive = (state[6] & 4) != 0;
        _rtcCycles = rtcCycles;
        state[SnapshotHeaderLength..].CopyTo(_ram);
    }

    /// <summary>Battery file payload: cartridge RAM plus persistent RTC registers, without volatile mapper selection.</summary>
    public byte[] CopyBatteryState()
    {
        if (!HasBattery) throw new InvalidOperationException("Ten kartridż nie ma podtrzymywanej bateryjnie pamięci.");
        var state = new byte[BatteryHeaderLength + _ram.Length];
        WriteHeader(state, "GBBT"u8);
        state[5] = (byte)((HasRtc ? 1 : 0) | (_rtcHalted ? 2 : 0) | (_rtcCarry ? 4 : 0) | (_hasRtcLatch ? 8 : 0));
        state[6] = _rtcSeconds; state[7] = _rtcMinutes; state[8] = _rtcHours;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(9), _rtcDays);
        state[11] = (byte)((_latchedHalted ? 1 : 0) | (_latchedCarry ? 2 : 0));
        state[12] = _latchedSeconds; state[13] = _latchedMinutes; state[14] = _latchedHours;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(15), _latchedDays);
        state[17] = _rtcLatch;
        BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(18), checked((int)_rtcCycles));
        BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(22), _ram.Length);
        _ram.CopyTo(state, BatteryHeaderLength);
        return state;
    }

    public void LoadBatteryState(ReadOnlySpan<byte> state)
    {
        if (!HasBattery || state.Length < BatteryHeaderLength || !HasMagic(state, "GBBT"u8) || state[4] != StateVersion
            || (state[5] & 0xF0) != 0 || state[11] > 3
            || state[6] > 63 || state[7] > 63 || state[8] > 31
            || state[12] > 63 || state[13] > 63 || state[14] > 31)
            throw new ArgumentException("Nieprawidłowy stan bateryjny kartridża Game Boy.", nameof(state));
        var days = BinaryPrimitives.ReadUInt16LittleEndian(state[9..]);
        var latchedDays = BinaryPrimitives.ReadUInt16LittleEndian(state[15..]);
        var rtcCycles = BinaryPrimitives.ReadInt32LittleEndian(state[18..]);
        var ramLength = BinaryPrimitives.ReadInt32LittleEndian(state[22..]);
        if (days > 0x1FF || latchedDays > 0x1FF || rtcCycles is < 0 or >= 4_194_304
            || ramLength != _ram.Length || state.Length != BatteryHeaderLength + _ram.Length
            || ((state[5] & 1) != 0) != HasRtc || (!HasRtc && (rtcCycles != 0 || state[5] != 0 || state[17] != 0)))
            throw new ArgumentException("Nieprawidłowy stan bateryjny kartridża Game Boy.", nameof(state));

        _rtcSeconds = state[6]; _rtcMinutes = state[7]; _rtcHours = state[8]; _rtcDays = days;
        _latchedSeconds = state[12]; _latchedMinutes = state[13]; _latchedHours = state[14]; _latchedDays = latchedDays;
        _rtcHalted = (state[5] & 2) != 0; _rtcCarry = (state[5] & 4) != 0; _hasRtcLatch = (state[5] & 8) != 0;
        _latchedHalted = (state[11] & 1) != 0; _latchedCarry = (state[11] & 2) != 0;
        _rtcLatch = state[17]; _rtcCycles = rtcCycles;
        state[BatteryHeaderLength..].CopyTo(_ram);
    }

    private int SelectedRomBank()
    {
        var bank = Mapper switch
        {
            GameBoyMapper.Mbc1 => (_bankHigh << (_mbc1Multicart ? 4 : 5)) | (_romBankLow & (_mbc1Multicart ? 0x0F : 0x1F)),
            GameBoyMapper.Mbc2 or GameBoyMapper.Mbc3 => _romBankLow,
            GameBoyMapper.Mbc5 => (_mbc5RomHigh << 8) | _romBankLow,
            _ => 1
        };
        if (Mapper == GameBoyMapper.Mbc1 && _romBankLow == 0) bank++;
        if (Mapper == GameBoyMapper.Mbc2 && bank == 0) bank = 1;
        if (Mapper == GameBoyMapper.Mbc3 && (bank & 0x7F) == 0) bank++;
        return bank;
    }

    private byte ReadRomBank(int bank, int offset)
    {
        if ((_romBanks & (_romBanks - 1)) == 0) bank &= _romBanks - 1;
        if ((uint)bank >= (uint)_romBanks) return 0xFF;
        return _rom[(bank * 0x4000) + offset];
    }

    // MBC1M boards repeat a valid header at the start of another 256 KiB game.
    // https://gekkio.fi/files/gb-docs/gbctr.pdf (MBC1 multicarts)
    private static bool IsMbc1Multicart(ReadOnlySpan<byte> rom)
    {
        const int gameOffset = 0x40000;
        if (rom.Length != 0x100000 || !rom.Slice(0x104, 48).SequenceEqual(rom.Slice(gameOffset + 0x104, 48))
            || rom[0x104] != 0xCE || rom[0x105] != 0xED) return false;
        byte checksum = 0;
        foreach (byte value in rom.Slice(gameOffset + 0x134, 0x19)) checksum = unchecked((byte)(checksum - value - 1));
        return checksum == rom[gameOffset + 0x14D];
    }

    private bool TryRamIndex(ushort address, out int index)
    {
        var bank = Mapper switch
        {
            GameBoyMapper.Mbc1 when _bankMode != 0 => _bankHigh,
            GameBoyMapper.Mbc3 when _mbc3Select <= 3 => _mbc3Select,
            GameBoyMapper.Mbc5 => _mbc5RamBank,
            _ => 0
        };
        if (_ram.Length == 512 && Mapper == GameBoyMapper.Mbc2)
        {
            index = address & 0x01FF;
            return true;
        }
        if (_ram.Length == 0x800)
        {
            index = (address - 0xA000) & 0x07FF;
            return true;
        }
        var ramBanks = _ram.Length / 0x2000;
        if (ramBanks > 0 && (ramBanks & (ramBanks - 1)) == 0) bank &= ramBanks - 1;
        index = bank * 0x2000 + (address & 0x1FFF);
        return index < _ram.Length;
    }

    private static void WriteHeader(Span<byte> destination, ReadOnlySpan<byte> magic)
    {
        magic.CopyTo(destination);
        destination[4] = StateVersion;
    }

    private static bool HasMagic(ReadOnlySpan<byte> state, ReadOnlySpan<byte> magic) => state[..4].SequenceEqual(magic);

    private byte ReadRtc(byte register) => register switch
    {
        0x08 => _hasRtcLatch ? _latchedSeconds : (byte)0,
        0x09 => _hasRtcLatch ? _latchedMinutes : (byte)0,
        0x0A => _hasRtcLatch ? _latchedHours : (byte)0,
        0x0B => _hasRtcLatch ? (byte)_latchedDays : (byte)0,
        _ => _hasRtcLatch ? (byte)(((_latchedDays >> 8) & 1) | (_latchedHalted ? 0x40 : 0) | (_latchedCarry ? 0x80 : 0)) : (byte)0
    };

    private void WriteRtc(byte register, byte value)
    {
        switch (register)
        {
            case 0x08: _rtcSeconds = (byte)(value & 0x3F); _rtcCycles = 0; break;
            case 0x09: _rtcMinutes = (byte)(value & 0x3F); break;
            case 0x0A: _rtcHours = (byte)(value & 0x1F); break;
            case 0x0B: _rtcDays = (ushort)((_rtcDays & 0x100) | value); break;
            case 0x0C:
                _rtcDays = (ushort)((_rtcDays & 0xFF) | ((value & 1) << 8));
                _rtcHalted = (value & 0x40) != 0;
                _rtcCarry = (value & 0x80) != 0;
                break;
        }
    }

    private static int DecodeRomLength(byte code) => code switch
    {
        <= 8 => 0x8000 << code,
        0x52 => 72 * 0x4000,
        0x53 => 80 * 0x4000,
        0x54 => 96 * 0x4000,
        _ => throw new NotSupportedException($"Nieobsługiwany rozmiar ROM: 0x{code:X2}.")
    };

    private static int DecodeRamLength(byte code) => code switch
    {
        0 => 0,
        1 => 2 * 1024,
        2 => 8 * 1024,
        3 => 32 * 1024,
        4 => 128 * 1024,
        5 => 64 * 1024,
        _ => throw new NotSupportedException($"Nieobsługiwany rozmiar RAM: 0x{code:X2}.")
    };
}
