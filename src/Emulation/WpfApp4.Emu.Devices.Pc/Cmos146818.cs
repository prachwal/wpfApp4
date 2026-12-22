using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

public sealed record Cmos146818State(int Version, byte[] Ram, byte Index, long SubsecondCycles, long PeriodicCycles);

// perf-reviewed 2026-12-03: przeniesione 1:1 z wpf-app (zmiana tylko przestrzeni nazw); Advance/In/Out bez alokacji (tablica _ram stała, bez LINQ i lambd); nie mierzono, kod nieruszony.
public sealed class Cmos146818 : IPortMapped
{
    private readonly byte[] _ram = new byte[64];
    private readonly Action? _requestIrq8;
    private readonly Action? _clearIrq8;
    private readonly long _cpuClockHz;
    private readonly string? _filePath;
    private readonly ushort _basePort;
    private byte _index;
    private long _subsecondCycles;
    private long _periodicCycles;

    public Cmos146818(Action? requestIrq8 = null, long cpuClockHz = 6_000_000, string? profile = null, string? storageDirectory = null, TimeProvider? timeProvider = null, int installedRamBytes = 2 * 1024 * 1024, ushort basePort = 0x70, Action? clearIrq8 = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        _requestIrq8 = requestIrq8;
        _clearIrq8 = clearIrq8;
        _cpuClockHz = cpuClockHz;
        _basePort = basePort;
        Ports = [new(basePort, (ushort)(basePort + 1))];
        Initialize5170(installedRamBytes);
        if (profile is not null)
        {
            var directory = storageDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp");
            _filePath = Path.Combine(directory, $"cmos-{profile}.bin");
        }
        if (_filePath is not null && File.Exists(_filePath))
        {
            var saved = File.ReadAllBytes(_filePath);
            if (saved.Length == _ram.Length) saved.CopyTo(_ram, 0);
        }
        SetCalendar(timeProvider?.GetLocalNow().DateTime ?? DateTime.Now);
        _ram[0x0C] = 0;
        _ram[0x0D] |= 0x80;
    }

    public string Name => "Motorola MC146818 CMOS RTC";
    public bool NmiMasked => _basePort == 0x70 && (_index & 0x80) != 0;
    public IReadOnlyList<PortRange> Ports { get; }

    public Cmos146818State CaptureState() => new(1, (byte[])_ram.Clone(), _index, _subsecondCycles, _periodicCycles);

    public static void ValidateState(Cmos146818State state, long cpuClockHz)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        if (state.Version != 1 || state.Ram is null || state.Ram.Length != 64
            || state.SubsecondCycles < 0 || state.SubsecondCycles >= cpuClockHz
            || state.PeriodicCycles < 0 || state.PeriodicCycles >= cpuClockHz)
            throw new InvalidDataException("Stan CMOS RTC ma nieprawidłową wersję, rozmiar pamięci lub fazę zegara.");
    }

    /// <summary>Restores only volatile in-memory state; the configured CMOS file remains untouched until a guest NVRAM write.</summary>
    public void RestoreState(Cmos146818State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state, _cpuClockHz);
        state.Ram.CopyTo(_ram, 0);
        _index = state.Index;
        _subsecondCycles = state.SubsecondCycles;
        _periodicCycles = state.PeriodicCycles;
    }

    public byte In(ushort port) => (port - _basePort) switch
    {
        0 => _index,
        1 => ReadRegister((byte)(_index & 0x3F)),
        _ => 0xFF
    };

    public byte PeekRegister(byte register)
    {
        register &= 0x3F;
        return register == 0x0A
            ? (byte)((_ram[register] & 0x7F) | (UpdateInProgress() ? 0x80 : 0))
            : _ram[register];
    }

    /// <summary>Sets the installed fixed disk type for the current machine without persisting a setup change.</summary>
    public void SetFixedDiskType(byte type)
    {
        _ram[0x12] = type;
        _ram[0x19] = 0; // typ 47 (tabela użytkownika) tylko przy SetFixedDiskUserType
        UpdateChecksum();
    }

    /// <summary>AT, dysk D: typ 1..14 z tabeli BIOS-u w bitach 3–0 CMOS 12h (0 = brak dysku); bity 7–4 (dysk C) zostają. Suma kontrolna przeliczana.</summary>
    public void SetSecondFixedDiskType(byte type)
    {
        _ram[0x12] = (byte)((_ram[0x12] & 0xF0) | (type & 0x0F));
        UpdateChecksum();
    }

    /// <summary>
    /// AT, dysk C o geometrii spoza tabeli BIOS-u: typ 47 (12h bity 7–4 = 0Fh, 19h = 47) i tabela użytkownika 1Bh–23h:
    /// 1Bh–1Ch cylindry (słowo, najpierw młodszy bajt), 1Dh głowice, 1Eh–1Fh write precomp, 20h bajt sterujący (bit 3 = więcej niż 8 głowic),
    /// 21h–22h landing zone, 23h sektory na ścieżkę. Write precomp i landing zone = liczba cylindrów (konwencja BIOS-ów AT).
    /// Bity 3–0 CMOS 12h (dysk D:) zostają bez zmian. Suma kontrolna 2Eh–2Fh przeliczana.
    /// </summary>
    public void SetFixedDiskUserType(int cylinders, int heads, int sectorsPerTrack)
    {
        _ram[0x12] = (byte)(0xF0 | (_ram[0x12] & 0x0F));
        _ram[0x19] = 47;
        _ram[0x1B] = (byte)cylinders; _ram[0x1C] = (byte)(cylinders >> 8);
        _ram[0x1D] = (byte)heads;
        _ram[0x1E] = (byte)cylinders; _ram[0x1F] = (byte)(cylinders >> 8);
        _ram[0x20] = (byte)(heads > 8 ? 0x08 : 0x00);
        _ram[0x21] = (byte)cylinders; _ram[0x22] = (byte)(cylinders >> 8);
        _ram[0x23] = (byte)sectorsPerTrack;
        UpdateChecksum();
    }

    /// <summary>Sets the BIOS boot sequence in CMOS registers 3Dh and 38h (1=floppy, 2=hard disk, 3=CD-ROM).</summary>
    public void SetBootOrder(byte first, byte second, byte third = 0)
    {
        _ram[0x3D] = (byte)((first & 0x0F) | ((second & 0x0F) << 4));
        _ram[0x38] = (byte)((_ram[0x38] & 0x0F) | ((third & 0x0F) << 4));
        UpdateChecksum();
    }

    /// <summary>
    /// Pamięć zainstalowana: 15h–16h base (do 640 KB), 17h–18h/30h–31h rozszerzona 1–16 MB, 34h–35h ponad 16 MB w blokach 64 KB.
    /// Ustawiana przy każdym starcie, bo plik CMOS jest utrwalany; bez zapisu do pliku.
    /// </summary>
    public void SetMemorySize(int installedRamBytes)
    {
        var ramKb = installedRamBytes / 1024;
        var conventionalKb = Math.Min(ramKb, 640);
        var extendedKb = Math.Clamp(ramKb - 1024, 0, 15 * 1024);
        _ram[0x15] = (byte)conventionalKb; _ram[0x16] = (byte)(conventionalKb >> 8);
        _ram[0x17] = (byte)extendedKb; _ram[0x18] = (byte)(extendedKb >> 8);
        _ram[0x30] = _ram[0x17]; _ram[0x31] = _ram[0x18];
        var above16MiBBlocks = Math.Clamp((installedRamBytes - 16 * 1024 * 1024) / (64 * 1024), 0, ushort.MaxValue);
        _ram[0x34] = (byte)above16MiBBlocks;
        _ram[0x35] = (byte)(above16MiBBlocks >> 8);
        UpdateChecksum();
    }

    /// <summary>Bit 1 bajtu wyposażenia 14h: zainstalowany koprocesor matematyczny (ustawiany z konfiguracji, bez zapisu ustawień).</summary>
    public void SetCoprocessorInstalled(bool installed)
    {
        _ram[0x14] = (byte)(installed ? _ram[0x14] | 0x02 : _ram[0x14] & ~0x02);
        UpdateChecksum();
    }

    /// <summary>Bit 2 bajtu wyposażenia 14h: urządzenie wskazujące PS/2 (BIOS kopiuje bajt do słowa wyposażenia INT 11h, a sterownik myszy Windows 3.x sprawdza ten bit).</summary>
    public void SetPointingDeviceInstalled(bool installed)
    {
        _ram[0x14] = (byte)(installed ? _ram[0x14] | 0x04 : _ram[0x14] & ~0x04);
        UpdateChecksum();
    }

    /// <summary>Bity 4–5 bajtu wyposażenia 14h: typ wyświetlacza AT (11b = monochromatyczny).</summary>
    public void SetMonochromeDisplay(bool monochrome)
    {
        _ram[0x14] = (byte)(monochrome ? _ram[0x14] | 0x30 : _ram[0x14] & ~0x30);
        UpdateChecksum();
    }

    /// <summary>Sets the installed floppy drive types for the current machine without persisting a setup change.</summary>
    public void SetFloppyDriveTypes(byte driveAType, byte driveBType)
    {
        _ram[0x10] = (byte)((driveAType << 4) | (driveBType & 0x0F));
        UpdateChecksum();
    }

    public void Out(ushort port, byte value)
    {
        if (port == _basePort) { _index = value; return; }
        if (port != _basePort + 1) return;
        var register = (byte)(_index & 0x3F);
        if (register == 0x0C || register == 0x0D) return;
        if (register == 0x0A)
        {
            var wasReset = DividerReset;
            _ram[register] = (byte)(value & 0x7F);
            if (DividerReset) _subsecondCycles = _periodicCycles = 0;
            else if (wasReset) _subsecondCycles = _cpuClockHz / 2;
            return;
        }
        if (register == 0x0B)
        {
            _ram[register] = (byte)((value & 0x80) != 0 ? value & ~0x10 : value);
            UpdateInterrupt();
            return;
        }
        _ram[register] = value;
        if (register is >= 0x0E and <= 0x3F) { UpdateChecksum(); Save(); }
    }

    public void Reset()
    {
        _index = 0;
        _ram[0x0B] &= 0x87; // RESET clears PIE, AIE, UIE and SQWE; calendar and RAM survive.
        if ((_ram[0x0C] & 0x80) != 0) _clearIrq8?.Invoke();
        _ram[0x0C] = 0;
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0 || DividerReset) return;
        _subsecondCycles += cycles;
        while (_subsecondCycles >= _cpuClockHz)
        {
            _subsecondCycles -= _cpuClockHz;
            if ((_ram[0x0B] & 0x80) == 0) UpdateClock();
        }
        var rate = _ram[0x0A] & 0x0F;
        var periodicHz = rate switch { 0 => 0, 1 => 256, 2 => 128, _ => 32768 >> (rate - 1) };
        if (periodicHz > 0)
        {
            _periodicCycles += cycles * periodicHz;
            var ticks = _periodicCycles / _cpuClockHz;
            _periodicCycles %= _cpuClockHz;
            if (ticks > 0)
            {
                _ram[0x0C] |= 0x40;
                UpdateInterrupt();
            }
        }
    }

    private byte ReadRegister(byte register)
    {
        if (register == 0x0A) return (byte)((_ram[register] & 0x7F) | (UpdateInProgress() ? 0x80 : 0));
        if (register != 0x0C) return _ram[register];
        var value = _ram[register];
        _ram[register] = 0;
        if ((value & 0x80) != 0) _clearIrq8?.Invoke();
        return value;
    }

    // UIP (0Ah bit 7) trwa około 244 µs przed każdą zmianą sekundy, jak w MC146818 (nie 1% sekundy).
    private bool DividerReset => (_ram[0x0A] & 0x60) == 0x60;
    private bool UpdateInProgress() => !DividerReset && (_ram[0x0B] & 0x80) == 0
        && _cpuClockHz - _subsecondCycles <= _cpuClockHz * 244 / 1_000_000;

    private void UpdateClock()
    {
        var binary = (_ram[0x0B] & 4) != 0;
        var hour24 = (_ram[0x0B] & 2) != 0;
        var second = Decode(_ram[0], binary);
        var minute = Decode(_ram[2], binary);
        var hour = DecodeHour(_ram[4], binary, hour24);
        var year = Math.Clamp(Decode(_ram[0x32], binary) * 100 + Decode(_ram[9], binary), 1, 9999);
        var date = new DateTime(year, Math.Clamp(Decode(_ram[8], binary), 1, 12), 1).AddDays(Math.Max(0, Decode(_ram[7], binary) - 1));
        var next = new DateTime(date.Year, date.Month, date.Day, hour, minute, second).AddSeconds(1);
        SetCalendar(next);
        _ram[0x0C] |= 0x10;
        if (AlarmMatches(binary, hour24)) _ram[0x0C] |= 0x20;
        UpdateInterrupt();
    }

    private bool AlarmMatches(bool binary, bool hour24) => MatchesAlarm(1, Decode(_ram[1], binary), Decode(_ram[0], binary)) && MatchesAlarm(3, Decode(_ram[3], binary), Decode(_ram[2], binary)) && MatchesAlarm(5, DecodeHour(_ram[5], binary, hour24), DecodeHour(_ram[4], binary, hour24));
    private bool MatchesAlarm(int index, int alarm, int current) => (_ram[index] & 0xC0) == 0xC0 || alarm == current;
    private void UpdateInterrupt()
    {
        var wasAsserted = (_ram[0x0C] & 0x80) != 0;
        var asserted = (_ram[0x0C] & _ram[0x0B] & 0x70) != 0;
        _ram[0x0C] = (byte)((_ram[0x0C] & 0x70) | (asserted ? 0x80 : 0));
        if (asserted && !wasAsserted) _requestIrq8?.Invoke();
        else if (!asserted && wasAsserted) _clearIrq8?.Invoke();
    }
    private void SetCalendar(DateTime now)
    {
        var binary = (_ram[0x0B] & 4) != 0;
        var hour24 = (_ram[0x0B] & 2) != 0;
        _ram[0] = Encode(now.Second, binary); _ram[2] = Encode(now.Minute, binary); _ram[4] = EncodeHour(now.Hour, binary, hour24);
        _ram[6] = Encode((int)now.DayOfWeek + 1, binary); _ram[7] = Encode(now.Day, binary); _ram[8] = Encode(now.Month, binary);
        _ram[9] = Encode(now.Year % 100, binary); _ram[0x32] = Encode(now.Year / 100, binary);
    }

    private void Initialize5170(int installedRamBytes)
    {
        _ram[0x0A] = 0x26; _ram[0x0B] = 0x02; _ram[0x0D] = 0x80;
        _ram[0x10] = 0x22; _ram[0x12] = 0x20; _ram[0x14] = 0x41;
        SetMemorySize(installedRamBytes);
    }
    private void UpdateChecksum() { var sum = 0; for (var i = 0x10; i <= 0x2D; i++) sum += _ram[i]; _ram[0x2E] = (byte)(sum >> 8); _ram[0x2F] = (byte)sum; }
    private void Save() { if (_filePath is null) return; Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!); File.WriteAllBytes(_filePath, _ram); }
    private static byte Bcd(int value) => (byte)((value / 10 << 4) | value % 10);
    private static int Decode(byte value, bool binary) => binary ? value : (value & 0x0F) + (value >> 4) * 10;
    private static byte Encode(int value, bool binary) => binary ? (byte)value : Bcd(value);
    private static int DecodeHour(byte value, bool binary, bool hour24) { var pm = !hour24 && (value & 0x80) != 0; var hour = Decode((byte)(value & 0x7F), binary); return hour24 ? hour : (hour % 12) + (pm ? 12 : 0); }
    private static byte EncodeHour(int hour, bool binary, bool hour24) => hour24
        ? Encode(hour, binary)
        : (byte)(Encode(hour % 12 == 0 ? 12 : hour % 12, binary) | (hour >= 12 ? 0x80 : 0));
}
