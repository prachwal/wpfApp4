using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>ROM-y Commodore 16 / Plus/4: BASIC 16 KiB ($8000), KERNAL 16 KiB ($C000), opcjonalnie ROM-y funkcji Plus/4 (3-plus-1, banki $8000 i $C000).</summary>
public sealed record Plus4RomSet(byte[] Basic, byte[] Kernal, byte[]? FunctionLow = null, byte[]? FunctionHigh = null)
{
    public const int RomSize = 0x4000;

    public void Validate()
    {
        if (Basic.Length != RomSize) throw new ArgumentException("BASIC Plus/4 musi miec 16 KiB.", nameof(Basic));
        if (Kernal.Length != RomSize) throw new ArgumentException("KERNAL Plus/4 musi miec 16 KiB.", nameof(Kernal));
        if (FunctionLow is { Length: not RomSize }) throw new ArgumentException("ROM funkcji (dolny) musi miec 16 KiB.", nameof(FunctionLow));
        if (FunctionHigh is { Length: not RomSize }) throw new ArgumentException("ROM funkcji (gorny) musi miec 16 KiB.", nameof(FunctionHigh));
    }
}

/// <summary>
/// Magistrala Commodore 16 / Plus/4: RAM (16/32/64 KB, lustrzany do rozmiaru), BASIC $8000 i KERNAL $C000 (z przelacznikiem ROM/RAM $FF3E/$FF3F i bankami $FDD0),
/// TED $FF00, klawiatura i joystick przez $FD30/$FF08, port procesora 7501 ($00/$01). Obraz to klatka TED z ramka.
/// </summary>
public sealed class Plus4Bus : IBus, IDevice, IMachineFrameDisplay<Plus4Frame>, IPlus4ExpansionPort, IJoystickInput, IAudioStreamSource, WpfApp4.Emu.Machines.Commodore.IC64LoaderBus
{
    private readonly object _gate = new();
    private readonly byte[] _ram;
    private readonly int _ramMask;
    private readonly Plus4RomSet _roms;
    private readonly Plus4Keyboard _keyboard;
    private byte[] _text = new byte[1000];
    private volatile int _joystick1, _joystick2;
    private long _frameVersion;
    private byte _portDdr, _portLatch = 0xFF, _fd30 = 0xFF, _ff08 = 0xFF;
    private int _lowBank, _highBank;
    private Plus4Cartridge? _cart;
    private int _resetRequested;
    public CbmIecBus? IecBus { get; set; }
    internal Plus4IecBinding? IecBinding { get; set; }
    internal Mos6551? Acia { get; set; }
    internal Plus4UserPort6529? UserPort { get; set; }
    internal byte CpuPortDdr => _portDdr;
    internal byte CpuPortLatch => _portLatch;

    public Plus4Bus(Plus4RomSet roms, Plus4Keyboard keyboard, bool pal, int ramKb)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        if (ramKb is not (16 or 32 or 64)) throw new ArgumentOutOfRangeException(nameof(ramKb), "Plus/4 ma 16, 32 albo 64 KB RAM.");
        _roms = roms;
        _keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        _ram = new byte[ramKb * 1024];
        _ramMask = _ram.Length - 1;
        Ted = new Ted7360(Fetch, pal);
        Tape = new Plus4TapeDeck(() => (_portDdr & 0x08) != 0 && (_portLatch & 0x08) == 0, Ted.ClockHz,
            () => (_portDdr & 0x02) != 0 && (_portLatch & 0x02) != 0);
        Reset();
    }

    public Ted7360 Ted { get; }

    /// <summary>Magnetofon (.tap) na porcie kasety.</summary>
    public Plus4TapeDeck Tape { get; }

    /// <summary>TED wstrzymuje procesor podczas pobierania znakow (zle linie).</summary>
    public bool CpuStalled { get { lock (_gate) return Ted.CpuStalled; } }

    public Plus4Cartridge? Cartridge { get { lock (_gate) return _cart; } }

    public void Insert(Plus4Cartridge cartridge)
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        lock (_gate) _cart = cartridge;
        PressReset();
    }

    public void Eject()
    {
        lock (_gate) _cart = null;
        PressReset();
    }

    public void PressReset() => Volatile.Write(ref _resetRequested, 1);

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;
    public string Name => "Plus/4 memory and I/O";

    public Plus4BusState CaptureState()
    {
        lock (_gate)
        {
            if (_cart is not null) throw new NotSupportedException("Snapshot Plus/4 z włożonym kartridżem nie jest obsługiwany.");
            return new Plus4BusState(Plus4BusState.CurrentVersion, _ram.Length, (byte[])_ram.Clone(), Ted.CaptureState(),
                _portDdr, _portLatch, _fd30, _ff08, _lowBank, _highBank, _halfCycle, _frameVersion);
        }
    }

    public void RestoreState(Plus4BusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            if (_cart is not null) throw new NotSupportedException("Snapshot Plus/4 z włożonym kartridżem nie jest obsługiwany.");
            if (state.Version != Plus4BusState.CurrentVersion || state.RamSize != _ram.Length || state.Ram.Length != _ram.Length
                || state.LowBank is < 0 or > 3 || state.HighBank is < 0 or > 3)
                throw new ArgumentException("Snapshot Plus/4 nie pasuje do konfiguracji pamięci.", nameof(state));
            state.Ram.CopyTo(_ram, 0); Ted.RestoreState(state.Ted);
            _portDdr = state.PortDdr; _portLatch = state.PortLatch; _fd30 = state.Fd30; _ff08 = state.Ff08;
            _lowBank = state.LowBank; _highBank = state.HighBank; _halfCycle = state.HalfCycle; _frameVersion = state.FrameVersion;
        }
    }

    /// <summary>Linia IRQ procesora: TED i ACIA.</summary>
    public bool Irq { get { lock (_gate) return Ted.Irq || Acia?.Irq == true; } }

    public int RamSize => _ram.Length;

    public byte Read(uint address)
    {
        if (address > 0xFFFF) return 0xFF;
        lock (_gate) return ReadLocked((ushort)address);
    }

    /// <summary>Odczyt dla debuggera bez skutków ubocznych: rejestry ACIA ($FD00-$FD0F) pomija, bo ich odczyt kasuje flagi.</summary>
    public byte Peek(ushort address)
    {
        if (address is >= 0xFD00 and <= 0xFD0F) return 0xFF;
        lock (_gate) return ReadLocked(address);
    }

    public void Write(uint address, byte value)
    {
        if (address > 0xFFFF) return;
        lock (_gate) WriteLocked((ushort)address, value);
    }

    private byte Fetch(int address, bool fromRom)
    {
        address &= 0xFFFF;
        if (fromRom && address >= 0x8000)
        {
            lock (_gate) return ReadRomLocked((ushort)address);
        }
        return _ram[address & _ramMask];
    }

    private byte ReadLocked(ushort address)
    {
        if (address == 0x0000) return _portDdr;
        if (address == 0x0001)
        {
            var tapeRead = Tape.PlayPressed ? Tape.ReadLevel : true;
            var input = tapeRead ? (byte)0xFF : (byte)0x2F; // taśma ściąga bity 4, 6 i 7 tylko podczas pracy; IEC spoczywa wysoko
            if (IecBus is { } iec)
            {
                if (!iec.ClockReleased) input &= 0xBF;
                if (!iec.DataReleased) input &= 0x7F;
            }
            return (byte)((_portLatch & _portDdr) | (~_portDdr & input));
        }
        if (address is >= 0xFF00 and <= 0xFF3F) return address == 0xFF08 ? ReadKeyboardAndJoystick() : Ted.Read(address);
        if (address is >= 0xFD00 and <= 0xFD0F) return Acia?.Read((uint)(address & 3)) ?? 0xFF;
        if (address is >= 0xFD10 and <= 0xFD1F)
        {
            var port = UserPort?.PortBPins ?? (byte)0xFF;
            return Tape.PlayPressed ? (byte)(port & 0xFB) : port;
        }
        if (address is >= 0xFD00 and <= 0xFEFF) return 0xFF;
        if (!Ted.RomSelected) return _ram[address & _ramMask];
        if (address is >= 0xFC00 and < 0xFD00) return _roms.Kernal[address & 0x3FFF];
        return ReadRomLocked(address);
    }

    private byte ReadRomLocked(ushort address)
    {
        if (address >= 0xC000)
            return _highBank is 2 or 3 && _cart is { } highCart && highCart.IsMapped(_highBank, address) ? highCart.Read(_highBank, address) : _highBank == 1 && _roms.FunctionHigh is { } high ? high[address & 0x3FFF] : _highBank == 0 ? _roms.Kernal[address & 0x3FFF] : (byte)0xFF;
        if (address >= 0x8000)
            return _lowBank is 2 or 3 && _cart is { } lowCart && lowCart.IsMapped(_lowBank, address) ? lowCart.Read(_lowBank, address) : _lowBank == 1 && _roms.FunctionLow is { } low ? low[address & 0x3FFF] : _lowBank == 0 ? _roms.Basic[address & 0x3FFF] : (byte)0xFF;
        return _ram[address & _ramMask];
    }

    private void WriteLocked(ushort address, byte value)
    {
        if (_cart?.WriteRegister(address, value) == true) return;
        switch (address)
        {
            case 0x0000: _portDdr = value; return;
            case 0x0001: _portLatch = value; return;
            case 0xFF3E: Ted.RomSelected = true; return;
            case 0xFF3F: Ted.RomSelected = false; return;
            case 0xFF08: _ff08 = value; Ted.Write(address, value); return;
            case >= 0xFF00 and <= 0xFF3D: Ted.Write(address, value); return;
            case 0xFD30: _fd30 = value; return;
            case >= 0xFD00 and <= 0xFD0F: Acia?.Write((uint)(address & 3), value); return;
            case >= 0xFD10 and <= 0xFD1F: UserPort?.Write(value); return;
            case >= 0xFDD0 and <= 0xFDDF: _lowBank = address & 3; _highBank = (address >> 2) & 3; return;
            case >= 0xFD00 and <= 0xFEFF: return;
        }
        _ram[address & _ramMask] = value;
    }

    // Klawiatura: wiersze wybiera iloczyn zapisow $FD30 i $FF08 (bit 0 = wiersz wybrany), kolumny czytane z $FF08.
    // Joystick: bit 2 = 0 wybiera port 1, bit 1 = 0 port 2 (gora, dol, lewo, prawo = bity 0-3, ogien = bit 6; aktywne niskim).
    private byte ReadKeyboardAndJoystick()
    {
        var mask = (byte)(_fd30 & _ff08);
        var result = _keyboard.ReadRows(mask);
        if ((_ff08 & 0x04) == 0) result &= JoystickLines(_joystick1);
        if ((_ff08 & 0x02) == 0) result &= JoystickLines(_joystick2);
        return result;
    }

    private static byte JoystickLines(int buttons)
    {
        var lines = (byte)0xFF;
        if ((buttons & (int)JoystickButtons.Up) != 0) lines &= 0xFE;
        if ((buttons & (int)JoystickButtons.Down) != 0) lines &= 0xFD;
        if ((buttons & (int)JoystickButtons.Left) != 0) lines &= 0xFB;
        if ((buttons & (int)JoystickButtons.Right) != 0) lines &= 0xF7;
        if ((buttons & (int)JoystickButtons.Fire) != 0) lines &= 0xBF;
        return lines;
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_ram);
            _keyboard.Reset();
            Ted.Reset();
            Acia?.Reset();
            UserPort?.Reset();
            Ted.RomSelected = true;
            _portDdr = 0; _portLatch = 0xFF; _fd30 = 0xFF; _ff08 = 0xFF; _lowBank = _highBank = 0;
            _cart?.Reset();
            _frameVersion++;
            IecBinding?.Reset();
        }
    }

    /// <summary>Zapisuje bajty wprost do RAM (pod ROM), np. przy ladowaniu z dysku; adresy poza RAM maszyny sa pomijane.</summary>
    public void LoadRam(int start, ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            for (var index = 0; index < data.Length && start + index < _ram.Length; index++) _ram[start + index] = data[index];
            _frameVersion++;
        }
    }

    // Nazwa pliku LOAD lezy w RAM (np. pod obszarem I/O $FD00-$FEFF), wiec napęd czyta RAM wprost, bez nakladki ROM/I-O.
    byte WpfApp4.Emu.Machines.Commodore.IC64LoaderBus.Read(uint address)
    {
        lock (_gate) return _ram[address & (uint)_ramMask];
    }

    private bool _halfCycle;

    /// <summary>
    /// Jeden cykl procesora: przy podwojnym zegarze TED (<see cref="Ted7360.DoubleClock"/>) tylko co drugi taktuje uklady (zwraca 0 zamiast 1 cyklu rzeczywistego).
    /// </summary>
    public int AdvanceCpuCycle()
    {
        bool fast;
        lock (_gate) fast = Ted.DoubleClock;
        if (fast)
        {
            _halfCycle = !_halfCycle;
            if (_halfCycle) return 0;
        }
        else _halfCycle = false;
        Advance(1);
        return 1;
    }

    /// <summary>Taktuje TED o <paramref name="cycles"/> cykli procesora; po ukonczonej klatce publikuje obraz.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;
        lock (_gate)
        {
            _keyboard.Advance(cycles);
            Tape.Advance(cycles);
            IecBinding?.Advance(cycles);
            if (Ted.Advance(cycles)) _frameVersion++;
        }
    }

    public (int Width, int Height) FrameSize => (Ted7360.CanvasWidth, Ted7360.CanvasHeight);

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != Ted7360.CanvasWidth * Ted7360.CanvasHeight) throw new ArgumentException("Bufor musi miec rozmiar klatki Plus/4.", nameof(argb));
        lock (_gate)
        {
            Ted.Canvas.CopyTo(argb);
            return _frameVersion;
        }
    }

    public long FrameVersion { get { lock (_gate) return _frameVersion; } }
    public int Columns => 40;
    public int Rows => 25;

    /// <summary>Kody ekranowe macierzy znakow TED (40 x 25) do emu_screen i testow.</summary>
    public ReadOnlySpan<byte> TextCells
    {
        get
        {
            lock (_gate)
            {
                var matrix = Ted.ScreenMatrix + 0x400;
                for (var index = 0; index < _text.Length; index++) _text[index] = _ram[(matrix + index) & _ramMask];
                return _text;
            }
        }
    }

    public int SampleRate => Ted.SampleRate;
    public int ReadSamples(Span<short> destination) => Ted.ReadSamples(destination);

    public int JoystickPorts => 2;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        if (port == 1) _joystick1 = (int)buttons & 0x1F; else _joystick2 = (int)buttons & 0x1F;
    }

    public JoystickButtons GetJoystick(int port) =>
        port is < 1 or > 2 ? throw new ArgumentOutOfRangeException(nameof(port)) : (JoystickButtons)((port == 1 ? _joystick1 : _joystick2) & 0x1F);
}
