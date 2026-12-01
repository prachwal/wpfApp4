using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Devices.Cia6526;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Devices.VicII;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>C64 CPU address space, 6510 port, I/O devices, color RAM and VIC text frame.</summary>
public sealed class C64Banking : IBus, IDevice, IC64MachineDisplay, IJoystickInput, IPaddleInput, IAudioStreamSource, IC64ExpansionPort, IC64LoaderBus
{
    private IC64Cartridge? _cart;
    private int _resetRequested;
    private volatile int _joystickState; // bity 0-4: port 1, bity 8-12: port 2
    private int _paddlePort1 = PackPaddle(PaddleState.Disconnected);
    private int _paddlePort2 = PackPaddle(PaddleState.Disconnected);
    public const int CellColumns = 40;
    public const int CellRows = 25;
    private const int CellCount = CellColumns * CellRows;
    private const int ColorRamSize = 0x400;
    private readonly object _gate = new();
    private readonly byte[] _ram = new byte[ushort.MaxValue + 1];
    private readonly byte[] _colorRam = new byte[ColorRamSize];
    private readonly byte[] _codes = new byte[CellCount];
    private readonly byte[] _colors = new byte[CellCount];
    private readonly byte[] _cellModes = new byte[CellCount];
    private readonly byte[] _cellBackgrounds = new byte[CellCount];
    private readonly byte[] _basic;
    private readonly byte[] _kernal;
    private readonly byte[] _chargen;
    private readonly C64Keyboard _keyboard;
    private readonly Cia6526 _cia1;
    private readonly Cia6526 _cia2;
    private readonly Mos6581Sid _sid;
    private readonly Mos6581Sid? _secondSid;
    private readonly ushort? _secondSidAddress;
    private readonly int _clockHz;
    private readonly int _todInputHz;
    private VicII? _vic;
    private long _todPhase;
    private byte _portDirection;
    private byte _portData;
    private byte _borderColor;
    private byte _backgroundColor;
    private long _frameVersion;

    public C64Banking(C64RomSet roms, C64Keyboard keyboard, Cia6526 cia1, Cia6526 cia2, Mos6581Sid sid, int clockHz, int todInputHz,
        Mos6581Sid? secondSid = null, ushort? secondSidAddress = null)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        _basic = roms.Basic.ToArray();
        _kernal = roms.Kernal.ToArray();
        _chargen = roms.Chargen.ToArray();
        _keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        _cia1 = cia1 ?? throw new ArgumentNullException(nameof(cia1));
        _cia2 = cia2 ?? throw new ArgumentNullException(nameof(cia2));
        _sid = sid ?? throw new ArgumentNullException(nameof(sid));
        if ((secondSid is null) != (secondSidAddress is null)
            || secondSidAddress is { } address && !C64Sid.IsSupportedSecondAddress(address))
            throw new ArgumentException("A second SID requires an address of $D420, $D500, or $DE00.", nameof(secondSidAddress));
        _secondSid = secondSid;
        _secondSidAddress = secondSidAddress;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(todInputHz);
        _clockHz = clockHz;
        _todInputHz = todInputHz;
        Reset();
    }

    public string Name => "C64 memory and I/O";
    int IMachineDisplay.Columns => CellColumns;
    int IMachineDisplay.Rows => CellRows;
    public long FrameVersion { get { lock (_gate) return VersionLocked(); } }

    // W trybie rastrowym każda ukończona klatka VIC to nowa wersja obrazu.
    private long VersionLocked() => _frameVersion + (_vic?.RasterActive == true ? _vic.FrameCount : 0);

    public bool RasterActive { get { lock (_gate) return _vic?.RasterActive == true; } }

    public (int Width, int Height) RasterSize => _vic is { } vic ? (vic.FrameWidth, vic.FrameHeight) : (0, 0);

    public long CopyRasterTo(Span<byte> colorIndices)
    {
        lock (_gate)
        {
            _vic?.CopyFrameIndices(colorIndices);
            return VersionLocked();
        }
    }
    public ReadOnlySpan<byte> TextCells { get { lock (_gate) { CopyFrame(); return _codes; } } }
    public ReadOnlySpan<byte> Colors { get { lock (_gate) { CopyFrame(); return _colors; } } }
    public byte BorderColor { get { lock (_gate) return _borderColor; } }
    public byte BackgroundColor { get { lock (_gate) return _backgroundColor; } }

    public bool Loram => (PortPins & 0x01) != 0;
    public bool Hiram => (PortPins & 0x02) != 0;
    public bool Charen => (PortPins & 0x04) != 0;

    /// <summary>Magnetofon na porcie kasety (bit 4 = klawisz PLAY/REC wciśnięty → 0, bit 5 = silnik, bit 3 = zapis); posuwany razem z zegarem maszyny.</summary>
    public WpfApp4.Emu.Devices.Cassette.CassetteDeck? Cassette { get; set; }
    public CbmIecBus? IecBus { get; set; }
    internal C64IecBinding? IecBinding { get; set; }
    internal Cbm1541DriveMachine? ExactDrive { get; set; }

    internal bool CassetteWriteLine => (PortPins & 0x08) != 0;
    internal bool CassetteMotorOn => (PortPins & 0x20) == 0;

    private byte PortPins
    {
        get
        {
            var pins = (byte)((_portData & _portDirection) | ~_portDirection);
            if ((_portDirection & 0x10) == 0 && Cassette is { Mode: WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing or WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording }) pins &= 0xEF;
            return pins;
        }
    }

    /// <summary>Zapisuje bajty wprost do RAM (pod ROM/IO), np. przy ładowaniu z dysku.</summary>
    public void LoadRam(int start, ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            data.CopyTo(_ram.AsSpan(start));
            _frameVersion++;
        }
    }

    public void AttachVic(VicII vic)
    {
        lock (_gate) _vic = vic ?? throw new ArgumentNullException(nameof(vic));
    }

    public byte Read(uint address)
    {
        if (address > ushort.MaxValue) return 0xFF;
        lock (_gate)
        {
            if (address == 0) return _portDirection;
            if (address == 1) return PortPins;
            var game = _cart?.Game == true;
            var exrom = _cart?.Exrom == true;
            if (game && !exrom) return ReadUltimax(address);
            if (address is >= 0x8000 and <= 0x9FFF && exrom && Loram && Hiram) return _cart!.ReadRoml((ushort)(address - 0x8000));
            if (address is >= 0xA000 and <= 0xBFFF)
            {
                if (game && exrom) return Hiram ? _cart!.ReadRomh((ushort)(address - 0xA000)) : _ram[address]; // 16K: nigdy BASIC
                if (Loram && Hiram) return _basic[address - 0xA000];
            }
            if (address is >= 0xE000 and <= 0xFFFF && Hiram) return _kernal[address - 0xE000];
            if (address is >= 0xD000 and <= 0xDFFF && (Loram || Hiram))
            {
                if (Charen) return ReadIo(address);
                if (!(game && exrom) || Hiram) return _chargen[address & 0x0FFF]; // 16K: CHAR tylko z HIRAM
            }
            return _ram[address];
        }
    }

    public void Write(uint address, byte value)
    {
        if (address > ushort.MaxValue) return;
        lock (_gate)
        {
            if (address == 0) { _portDirection = value; return; }
            if (address == 1) { _portData = value; return; }
            if (_cart is { Game: true, Exrom: false }) // Ultimax: RAM tylko $0000-$0FFF, IO zawsze, reszta ignorowana
            {
                if (address < 0x1000) { _ram[address] = value; if (IsScreenRamAddress(address)) _frameVersion++; }
                else if (address is >= 0xD000 and <= 0xDFFF) WriteIo(address, value);
                else if (address is >= 0x8000 and <= 0x9FFF) _cart.WriteRoml((ushort)(address - 0x8000), value);
                else if (address >= 0xE000) _cart.WriteRomh((ushort)(address - 0xE000), value);
                return;
            }
            if (address is >= 0x8000 and <= 0x9FFF && _cart is { Exrom: true } && Loram && Hiram)
            {
                _cart.WriteRoml((ushort)(address - 0x8000), value);
                _ram[address] = value;
                return;
            }
            if (address is >= 0xA000 and <= 0xBFFF && _cart is { Game: true, Exrom: true } && Hiram)
            {
                _cart.WriteRomh((ushort)(address - 0xA000), value);
                _ram[address] = value;
                return;
            }
            if (address is >= 0xD000 and <= 0xDFFF && (Loram || Hiram) && Charen)
            {
                WriteIo(address, value);
                return;
            }
            _ram[address] = value;
            if (IsScreenRamAddress(address)) _frameVersion++;
            if (address == 0xFF00) _cart?.WriteFf00(value);
        }
    }

    private byte ReadUltimax(uint address) => address switch
    {
        < 0x1000 => _ram[address],
        >= 0x8000 and <= 0x9FFF => _cart!.ReadRoml((ushort)(address - 0x8000)),
        >= 0xD000 and <= 0xDFFF => ReadIo(address),
        >= 0xE000 => _cart!.ReadRomh((ushort)(address - 0xE000)),
        _ => 0xFF // ponytail: otwarta szyna = $FF; VICE zwraca ostatni bajt VIC
    };

    public IC64Cartridge? Cartridge { get { lock (_gate) return _cart; } }
    public bool CartridgeNmi { get { lock (_gate) return _cart?.Nmi == true; } }
    public bool CartridgeIrq { get { lock (_gate) return _cart?.Irq == true; } }
    public int TakeDmaCycles() { lock (_gate) return _cart?.TakeDmaCycles() ?? 0; }

    public void Insert(IC64Cartridge cartridge)
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        (cartridge as IC64RamClient)?.AttachRam(address => _ram[address], DmaWriteRam);
        lock (_gate)
        {
            if (!ReferenceEquals(_cart, cartridge) && _cart is RrNetCartridge previous) previous.Dispose();
            _cart = cartridge;
        }
        PressReset();
    }

    /// <summary>Zapis RAM z urządzenia DMA (REU): odświeża podgląd ekranu tak jak zapis procesora.</summary>
    private void DmaWriteRam(ushort address, byte value)
    {
        _ram[address] = value;
        if (IsScreenRamAddress(address)) _frameVersion++;
    }

    public void Eject()
    {
        lock (_gate)
        {
            if (_cart is RrNetCartridge previous) previous.Dispose();
            _cart = null;
        }
        PressReset();
    }

    public void PressReset() => Volatile.Write(ref _resetRequested, 1);

    public void PressFreeze()
    {
        lock (_gate) _cart?.Freeze();
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public byte ReadVicMemory(ushort address)
    {
        lock (_gate) return ReadVicMemoryLocked(address);
    }

    public byte ReadColorRam(ushort offset)
    {
        lock (_gate) return (byte)(0xF0 | _colorRam[offset & 0x03FF]);
    }

    public long CopyFrameTo(Span<byte> screenCodes, Span<byte> colors, Span<byte> cellModes, Span<byte> cellBackgrounds,
        out byte borderColor, out byte backgroundColor, out byte multicolor1, out byte multicolor2, out bool lowerCaseCharset)
    {
        if (screenCodes.Length != CellCount) throw new ArgumentException("Ekran C64 wymaga 1000 kodów.", nameof(screenCodes));
        if (colors.Length != CellCount) throw new ArgumentException("Ekran C64 wymaga 1000 kolorów.", nameof(colors));
        if (cellModes.Length != CellCount) throw new ArgumentException("Ekran C64 wymaga 1000 trybów komórek.", nameof(cellModes));
        if (cellBackgrounds.Length != CellCount) throw new ArgumentException("Ekran C64 wymaga 1000 teł komórek.", nameof(cellBackgrounds));
        lock (_gate)
        {
            CopyFrame();
            _codes.CopyTo(screenCodes);
            _colors.CopyTo(colors);
            _cellModes.CopyTo(cellModes);
            _cellBackgrounds.CopyTo(cellBackgrounds);
            borderColor = _borderColor;
            backgroundColor = _backgroundColor;
            multicolor1 = (byte)((_vic?.Read(0x22) ?? 0) & 0x0F);
            multicolor2 = (byte)((_vic?.Read(0x23) ?? 0) & 0x0F);
            lowerCaseCharset = ((_vic?.Read(0x18) ?? 0x14) & 0x02) != 0;
            return _frameVersion;
        }
    }

    public long CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != CellCount) throw new ArgumentException("Ekran C64 wymaga 1000 komórek.", nameof(destination));
        lock (_gate)
        {
            CopyFrame();
            _codes.CopyTo(destination);
            return _frameVersion;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_ram);
            Array.Fill(_colorRam, (byte)14);
            _portDirection = 0x2F;
            _portData = 0x37;
            _borderColor = 14;
            _backgroundColor = 6;
            _keyboard.Reset();
            _cia1.Reset();
            _cia2.Reset();
            IecBinding?.Reset();
            _cia1.SetTod(false);
            _cia2.SetTod(false);
            _todPhase = 0;
            _sid.Reset();
            _secondSid?.Reset();
            _cart?.Reset();
            _vic?.Reset();
            Array.Fill(_ram, (byte)0x20, 0x0400, CellCount);
            _frameVersion++;
            CopyFrame();
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        lock (_gate)
        {
            _keyboard.Advance(cycles);
            _cia1.Advance(cycles);
            _cia2.Advance(cycles);
            IecBinding?.Advance(cycles);
            ExactDrive?.Advance(cycles);
            UpdatePaddleInput();
            _sid.Advance(cycles);
            _secondSid?.Advance(cycles);
            Cassette?.Advance(cycles);
            _cart?.Advance(cycles);
            _vic?.Advance(cycles);
            AdvanceTodClock(cycles);
        }
    }

    private void AdvanceTodClock(long cycles)
    {
        var wholeSeconds = cycles / _clockHz;
        var remainderCycles = cycles % _clockHz;
        var scaledRemainder = _todPhase + (remainderCycles * _todInputHz);
        var wholePulses = wholeSeconds > long.MaxValue / _todInputHz
            ? long.MaxValue
            : wholeSeconds * _todInputHz;
        var fractionalPulses = scaledRemainder / _clockHz;
        var pulses = wholePulses > long.MaxValue - fractionalPulses
            ? long.MaxValue
            : wholePulses + fractionalPulses;
        _todPhase = scaledRemainder % _clockHz;
        _cia1.AdvanceTodPulses(pulses);
        _cia2.AdvanceTodPulses(pulses);
    }

    private byte ReadIo(uint address)
    {
        if (IsSecondSidAddress(address)) return _secondSid!.Read(address & 0x1F);
        return address switch
        {
            >= 0xD000 and <= 0xD3FF => _vic?.Read((address - 0xD000) & 0x3F) ?? 0xFF,
            >= 0xD400 and <= 0xD7FF => ReadPrimarySid(address - 0xD400),
            >= 0xD800 and <= 0xDBFF => ReadColorRam((ushort)(address - 0xD800)),
            >= 0xDC00 and <= 0xDCFF => ReadCia1(address - 0xDC00),
            >= 0xDD00 and <= 0xDDFF => ReadCia2(address - 0xDD00),
            >= 0xDE00 and <= 0xDEFF => _cart?.ReadIo1((byte)address) ?? 0xFF,
            >= 0xDF00 and <= 0xDFFF => _cart?.ReadIo2((byte)address) ?? 0xFF,
            _ => 0xFF
        };
    }

    private void WriteIo(uint address, byte value)
    {
        if (IsSecondSidAddress(address))
        {
            _secondSid!.Write(address & 0x1F, value);
            return;
        }
        switch (address)
        {
            case >= 0xD000 and <= 0xD3FF:
                _vic?.Write((address - 0xD000) & 0x3F, value);
                if ((address & 0x3F) is 0x11 or 0x12 or 0x16 or 0x18 or 0x20 or 0x21 or 0x22 or 0x23 or 0x24)
                    _frameVersion++;
                break;
            case >= 0xD400 and <= 0xD7FF: _sid.Write(address - 0xD400, value); break;
            case >= 0xD800 and <= 0xDBFF:
                _colorRam[(address - 0xD800) & 0x03FF] = (byte)(value & 0x0F);
                _frameVersion++;
                break;
            case >= 0xDC00 and <= 0xDCFF:
                _cia1.Write(address - 0xDC00, value);
                UpdatePaddleInput();
                break;
            case >= 0xDD00 and <= 0xDDFF: _cia2.Write(address - 0xDD00, value); _frameVersion++; break;
            case >= 0xDE00 and <= 0xDEFF: _cart?.WriteIo1((byte)address, value); break;
            case >= 0xDF00 and <= 0xDFFF: _cart?.WriteIo2((byte)address, value); break;
        }
    }

    // Joystick 2 jest podłączony do portu A CIA1 (DC00), joystick 1 do portu B (DC01); bity aktywne niskim (wciśnięty = 0) i łączone z macierzą klawiatury.
    public int SampleRate => _sid.SampleRate;

    public int ReadSamples(Span<short> destination) => C64Sid.ReadMixedSamples(_sid, _secondSid, destination);

    private bool IsSecondSidAddress(uint address) => _secondSid is not null && (address & 0xFFE0) == _secondSidAddress;

    public int JoystickPorts => 2;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        var shift = (port - 1) * 8;
        int current, updated;
        do
        {
            current = _joystickState;
            updated = (current & ~(0x1F << shift)) | (((int)buttons & 0x1F) << shift);
        }
        while (Interlocked.CompareExchange(ref _joystickState, updated, current) != current);
    }

    public JoystickButtons GetJoystick(int port) =>
        port is < 1 or > 2 ? throw new ArgumentOutOfRangeException(nameof(port))
            : (JoystickButtons)(((_joystickState >> ((port - 1) * 8)) & 0x1F) | (GetPaddle(port).Button ? (int)JoystickButtons.Fire : 0));

    public void SetPaddle(int port, PaddleState state)
    {
        var packed = PackPaddle(state);
        if (port == 1) Interlocked.Exchange(ref _paddlePort1, packed);
        else if (port == 2) Interlocked.Exchange(ref _paddlePort2, packed);
        else throw new ArgumentOutOfRangeException(nameof(port));
        UpdatePaddleInput();
    }

    public PaddleState GetPaddle(int port) => port switch
    {
        1 => UnpackPaddle(Volatile.Read(ref _paddlePort1)),
        2 => UnpackPaddle(Volatile.Read(ref _paddlePort2)),
        _ => throw new ArgumentOutOfRangeException(nameof(port))
    };

    private byte ReadCia1(uint register)
    {
        if ((register & 0x0F) == 0) _cia1.PortAInput = (byte)(_keyboard.ReadRows(_cia1.Read(1)) & ~((_joystickState >> 8) & 0x1F));
        if ((register & 0x0F) == 1) _cia1.PortBInput = (byte)(_keyboard.ReadColumns(_cia1.Read(0)) & ~(_joystickState & 0x1F));
        UpdatePaddleInput();
        // Joystick zwiera linie portu do masy także na pinach wyjściowych (KERNAL ustawia DDR A na $FF przy skanowaniu klawiatury), więc odczyt = stan pinów.
        var value = _cia1.Read(register);
        if ((register & 0x0F) == 0) value &= (byte)~(int)GetJoystick(2);
        if ((register & 0x0F) == 1) value &= (byte)~(int)GetJoystick(1);
        return value;
    }

    private byte ReadPrimarySid(uint offset)
    {
        UpdatePaddleInput();
        return _sid.Read(offset);
    }

    private void UpdatePaddleInput()
    {
        var selection = (_cia1.Read(0) >> 6) & 0x03;
        var selected = selection switch
        {
            1 => GetPaddle(1),
            2 => GetPaddle(2),
            _ => PaddleState.Disconnected
        };
        _sid.SetPotentiometerInput(selected.X, selected.Y);
    }

    private static int PackPaddle(PaddleState state) => state.X | (state.Y << 8) | (state.Button ? 1 << 16 : 0);
    private static PaddleState UnpackPaddle(int value) => new((byte)value, (byte)(value >> 8), (value & (1 << 16)) != 0);

    private byte ReadCia2(uint register)
    {
        if ((register & 0x0F) == 0 && IecBus is not null)
        {
            var input = (byte)(0x3B | (_cia2.PortAInput & 0x04));
            if (IecBus.ClockReleased) input |= 0x40;
            if (IecBus.DataReleased) input |= 0x80;
            _cia2.PortAInput = input;
        }
        return _cia2.Read(register);
    }

    private void CopyFrame()
    {
        var vic = _vic;
        var bank = (~_cia2.Read(0u)) & 0x03;
        var registers = vic?.Read(0x18) ?? 0x14;
        var screenBase = ((registers >> 4) & 0x0F) * 0x400;
        var extendedColor = vic is not null && (vic.Read(0x11) & 0x40) != 0;
        var multicolor = vic is not null && (vic.Read(0x16) & 0x10) != 0;
        var defaultBackground = (byte)((vic?.Read(0x21) ?? 6) & 0x0F);
        for (var index = 0; index < CellCount; index++)
        {
            var code = ReadVicMemoryLocked((ushort)(screenBase + index));
            var color = _colorRam[index];
            _codes[index] = code;
            _colors[index] = _colorRam[index];
            _cellModes[index] = extendedColor ? (byte)2 : multicolor && (color & 0x08) != 0 ? (byte)1 : (byte)0;
            _cellBackgrounds[index] = extendedColor
                ? (byte)((vic?.Read((uint)(0x21 + (code >> 6))) ?? 0) & 0x0F)
                : defaultBackground;
        }
        _borderColor = (byte)((vic?.Read(0x20) ?? 14) & 0x0F);
        _backgroundColor = defaultBackground;
    }

    private bool IsScreenRamAddress(uint address)
    {
        var bank = ((~_cia2.Read(0u)) & 0x03) * 0x4000;
        if (address < bank || address >= bank + 0x4000) return false;
        var vicAddress = (int)(address - bank);
        if (bank is 0 or 0x8000 && vicAddress is >= 0x1000 and < 0x2000) return false;
        var screenBase = (((_vic?.Read(0x18) ?? 0x14) >> 4) & 0x0F) * 0x400;
        return ((vicAddress - screenBase) & 0x3FFF) < CellCount;
    }

    private byte ReadVicMemoryLocked(ushort address)
    {
        var vicAddress = (ushort)(address & 0x3FFF);
        var bank = (~_cia2.Read(0u)) & 0x03;
        if (_cart is { Game: true, Exrom: false })
            return (vicAddress & 0x3000) == 0x3000 ? _cart.ReadRomh((ushort)(0x1000 | (vicAddress & 0x0FFF))) : _ram[(bank * 0x4000) + vicAddress];
        if (bank is 0 or 2 && vicAddress is >= 0x1000 and < 0x2000)
            return _chargen[vicAddress - 0x1000];
        return _ram[(bank * 0x4000) + vicAddress];
    }
}
