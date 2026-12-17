using WpfApp4.Emu.Machines.Commodore;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.VicII;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Devices.Sid;

namespace WpfApp4.Emu.Machines.C64.Cycle;

/// <summary>
/// Magistrala C64 dla maszyny cyklowej: mapa pamieci C64; VIC-II i CIA to zaimportowane uklady cyklowe (Emulator.Chips.*).
/// VIC i CIA sa taktowane z petli maszyny, nie z <see cref="Advance"/>; obraz to raster VIC.
/// </summary>
public sealed class C64CycleBus : IBus, IDevice, IC64MachineDisplay, IJoystickInput, IPaddleInput, IC64LightPenInput, IAudioStreamSource, IC64ExpansionPort, IC64LoaderBus, IC64HostMemory, ICiaPortInputSource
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
    private C64VicIIRegisters? _vic;
    private readonly C64VicIITimingProfile _vicProfile;
    private readonly C64VicIIBorderGeometry _borderGeometry;
    private int _lightPenButton;
    private C64VicIIFrame? _latestFrame;
    private long _frameSequence;
    private byte _portDirection;
    private byte _portData;
    private byte _borderColor;
    private byte _backgroundColor;
    private long _frameVersion;

    public C64CycleBus(C64RomSet roms, C64Keyboard keyboard, Cia6526 cia1, Cia6526 cia2, Mos6581Sid sid,
        Mos6581Sid? secondSid = null, ushort? secondSidAddress = null,
        C64VicIITimingProfile? vicProfile = null, C64VicIIBorderGeometry? borderGeometry = null)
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
        _vicProfile = vicProfile ?? C64VicIITimingProfile.Pal6569;
        _borderGeometry = borderGeometry ?? C64VicIIBorderGeometry.Pal6569;
        cia1.AddInputSource(this);
        cia1.PortAPinsChanged += UpdatePaddleInput;
        Reset();
    }

    public string Name => "C64 memory and I/O";
    int IMachineDisplay.Columns => CellColumns;
    int IMachineDisplay.Rows => CellRows;
    public long FrameVersion => Interlocked.Read(ref _frameSequence);

    // Obraz zawsze pochodzi z rastra VIC-II (tekst, bitmapa i sprite rysuje ten sam kompozytor).
    public bool RasterActive => true;

    public (int Width, int Height) RasterSize
    {
        get
        {
            var frame = Volatile.Read(ref _latestFrame);
            return frame is null
                ? (C64VicIIFrameRenderer.VisibleWidth, _borderGeometry.OutputHeight(_vicProfile))
                : (frame.VisibleWidth, frame.VisibleHeight);
        }
    }

    /// <summary>Zapamietuje ukonczona klatke VIC; wolane z petli maszyny.</summary>
    internal void PublishFrame(C64VicIIFrame frame)
    {
        Volatile.Write(ref _latestFrame, frame);
        Interlocked.Increment(ref _frameSequence);
    }

    public long CopyRasterTo(Span<byte> colorIndices)
    {
        var frame = Volatile.Read(ref _latestFrame);
        if (frame is null)
        {
            colorIndices.Fill((byte)((_vic?.BorderColor ?? 14) & 0x0F));
            return FrameVersion;
        }
        var pixels = frame.VisiblePixels.Span;
        var count = Math.Min(pixels.Length, colorIndices.Length);
        for (var i = 0; i < count; i++) colorIndices[i] = (byte)(pixels[i].Index & 0x0F);
        return FrameVersion;
    }

    public ReadOnlySpan<byte> TextCells { get { lock (_gate) { CopyFrame(); return _codes; } } }
    public ReadOnlySpan<byte> Colors { get { lock (_gate) { CopyFrame(); return _colors; } } }
    public byte BorderColor { get { lock (_gate) return _borderColor; } }
    public byte BackgroundColor { get { lock (_gate) return _backgroundColor; } }

    public bool Loram => (((_portData & _portDirection) | ~_portDirection) & 0x01) != 0;
    public bool Hiram => (((_portData & _portDirection) | ~_portDirection) & 0x02) != 0;
    public bool Charen => (((_portData & _portDirection) | ~_portDirection) & 0x04) != 0;
    internal bool HasCartridge => _cart is not null;
    internal bool IsCassetteActive => Cassette is { Mode: not WpfApp4.Emu.Devices.Cassette.CassetteMode.Stopped };

    /// <summary>Magnetofon na porcie kasety (bit 4 = klawisz PLAY/REC wciśnięty → 0, bit 5 = silnik, bit 3 = zapis); posuwany razem z zegarem maszyny.</summary>
    public WpfApp4.Emu.Devices.Cassette.CassetteDeck? Cassette { get; set; }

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

    public void AttachVic(C64VicIIRegisters vic)
    {
        lock (_gate) _vic = vic ?? throw new ArgumentNullException(nameof(vic));
    }

    // perf-reviewed 2026-12-02: ścieżka bez kartridża bez blokady (ROM/RAM) i szybki odczyt RAM (commity 627c1f7 i f3be42b, perf(c64)).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(uint address)
    {
        if (address > ushort.MaxValue) return 0xFF;
        // Lock-free fast paths when no cartridge is mounted (covers ~98% of CPU cycles: RAM + KERNAL/BASIC ROM)
        if (_cart is null)
        {
            if (address >= 2 && address < 0x8000) return _ram[address];
            if (address >= 0xE000)
            {
                byte bank = (byte)((_portData & _portDirection) | ~_portDirection);
                return (bank & 0x02) != 0 ? _kernal[address - 0xE000] : _ram[address];
            }
            if (address >= 0xA000 && address <= 0xBFFF)
            {
                byte bank = (byte)((_portData & _portDirection) | ~_portDirection);
                return (bank & 0x03) == 0x03 ? _basic[address - 0xA000] : _ram[address];
            }
            if (address >= 0x8000 && address <= 0x9FFF) return _ram[address];
            if (address >= 0xC000 && address <= 0xCFFF) return _ram[address];
        }
        lock (_gate)
        {
            if (address == 0) return _portDirection;
            if (address == 1) return PortPins;
            var cart = _cart;
            var bank = (byte)((_portData & _portDirection) | ~_portDirection);
            var loram = (bank & 0x01) != 0;
            var hiram = (bank & 0x02) != 0;
            var charen = (bank & 0x04) != 0;
            if (cart is null)
            {
                if (address >= 0xE000) return hiram ? _kernal[address - 0xE000] : _ram[address];
                if (address >= 0xD000) return (loram || hiram) ? (charen ? ReadIo(address) : _chargen[address & 0x0FFF]) : _ram[address];
                if (address >= 0xA000 && address <= 0xBFFF && loram && hiram) return _basic[address - 0xA000];
                return _ram[address];
            }
            var game = cart.Game;
            var exrom = cart.Exrom;
            if (game && !exrom) return ReadUltimax(address);
            if (address is >= 0x8000 and <= 0x9FFF && exrom && loram && hiram) return cart.ReadRoml((ushort)(address - 0x8000));
            if (address is >= 0xA000 and <= 0xBFFF)
            {
                if (game && exrom) return hiram ? cart.ReadRomh((ushort)(address - 0xA000)) : _ram[address]; // 16K: nigdy BASIC
                if (loram && hiram) return _basic[address - 0xA000];
            }
            if (address >= 0xE000 && hiram) return _kernal[address - 0xE000];
            if (address is >= 0xD000 and <= 0xDFFF && (loram || hiram))
            {
                if (charen) return ReadIo(address);
                if (!(game && exrom) || hiram) return _chargen[address & 0x0FFF]; // 16K: CHAR tylko z HIRAM
            }
            return _ram[address];
        }
    }

    // perf-reviewed 2026-12-02: szybka ścieżka zapisu do RAM poza ekranem gdy brak kartridża (commit f3be42b, perf(6502)).
    public void Write(uint address, byte value)
    {
        if (address > ushort.MaxValue) return;
        // Fast path: $0002-$7FFF with no cartridge and outside screen RAM
        if (_cart is null && address >= 2 && address < 0x8000)
        {
            _ram[address] = value;
            if (IsScreenRamAddress(address)) _frameVersion++;
            return;
        }
        lock (_gate)
        {
            if (address == 0) { _portDirection = value; return; }
            if (address == 1) { _portData = value; return; }
            var cart = _cart;
            var bank = (byte)((_portData & _portDirection) | ~_portDirection);
            var loram = (bank & 0x01) != 0;
            var hiram = (bank & 0x02) != 0;
            var charen = (bank & 0x04) != 0;
            if (cart is { Game: true, Exrom: false }) // Ultimax: RAM tylko $0000-$0FFF, IO zawsze, reszta ignorowana
            {
                if (address < 0x1000) { _ram[address] = value; if (IsScreenRamAddress(address)) _frameVersion++; }
                else if (address is >= 0xD000 and <= 0xDFFF) WriteIo(address, value);
                else if (address is >= 0x8000 and <= 0x9FFF) cart.WriteRoml((ushort)(address - 0x8000), value);
                else if (address >= 0xE000) cart.WriteRomh((ushort)(address - 0xE000), value);
                return;
            }
            if (cart is not null)
            {
                if (address is >= 0x8000 and <= 0x9FFF && cart.Exrom && loram && hiram)
                {
                    cart.WriteRoml((ushort)(address - 0x8000), value);
                    _ram[address] = value;
                    return;
                }
                if (address is >= 0xA000 and <= 0xBFFF && cart.Game && cart.Exrom && hiram)
                {
                    cart.WriteRomh((ushort)(address - 0xA000), value);
                    _ram[address] = value;
                    return;
                }
            }
            if (address is >= 0xD000 and <= 0xDFFF && (loram || hiram) && charen)
            {
                WriteIo(address, value);
                return;
            }
            _ram[address] = value;
            if (IsScreenRamAddress(address)) _frameVersion++;
            if (address == 0xFF00) cart?.WriteFf00(value);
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
    // Te trzy zapytania idą w każdym cyklu CPU; bez kartridża (zwykle) nie ma czego chronić blokadą.
    // Sampled twice per cycle, so no lock: the reference is read with acquire semantics and the flag as a plain read.
    // A freeze or an insert from the user interface shows up at the next sample.
    public bool CartridgeNmi => Volatile.Read(ref _cart)?.Nmi == true;
    public bool CartridgeIrq { get { if (Volatile.Read(ref _cart) is null) return false; lock (_gate) return _cart?.Irq == true; } }
    public int TakeDmaCycles() { if (Volatile.Read(ref _cart) is null) return 0; lock (_gate) return _cart?.TakeDmaCycles() ?? 0; }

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

    // Klawiatura i joysticki na CIA1: PA czyta wiersze wybrane przez PB, PB czyta kolumny wybrane przez PA; wcisniecie = 0.
    public void Sample(byte portAPins, byte portBPins, out byte portAInput, out byte portBInput)
    {
        UpdatePaddleInput(portAPins);
        portAInput = (byte)(_keyboard.ReadRows(portBPins) & ~(int)GetJoystick(2));
        portBInput = (byte)(_keyboard.ReadColumns(portAPins) & ~(int)GetJoystick(1));
    }

    private int VicBank => C64CiaVicBank.FromPortAPins(_cia2.PortAPins);

    // IC64HostMemory: fizyczny widok VIC dla schedulera (bank podaje scheduler).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadVic(byte bank, ushort offset)
    {
        if (_cart is { Game: true, Exrom: false })
            return (offset & 0x3000) == 0x3000 ? _cart.ReadRomh((ushort)(0x1000 | (offset & 0x0FFF))) : _ram[(bank * 0x4000) + offset];
        if ((bank & 1) == 0 && offset is >= 0x1000 and < 0x2000) return _chargen[offset - 0x1000];
        return _ram[(bank * 0x4000) + offset];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadVicColorRam(ushort offset) => (byte)(_colorRam[offset & 0x03FF] & 0x0F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadRam(ushort address) => _ram[address];

    public C64CycleBusState CaptureState()
    {
        lock (_gate)
        {
            if (_cart is not null and not ReuCartridge) throw new NotSupportedException("Migawki C64 cycle nie obejmuja jeszcze stanu wlozonego kartridza.");
            return new C64CycleBusState(C64CycleBusState.CurrentVersion, (byte[])_ram.Clone(), (byte[])_colorRam.Clone(),
                _portDirection, _portData, _borderColor, _backgroundColor, _joystickState, _paddlePort1, _paddlePort2,
                _lightPenButton, Volatile.Read(ref _resetRequested) != 0);
        }
    }

    public void ValidateState(C64CycleBusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != C64CycleBusState.CurrentVersion || state.Ram.Length != _ram.Length || state.ColorRam.Length != _colorRam.Length
            || (state.BorderColor & 0xF0) != 0 || (state.BackgroundColor & 0xF0) != 0 || state.LightPenButton is < 0 or > 1)
            throw new ArgumentException("Nieprawidlowy stan magistrali C64 cycle.", nameof(state));
        lock (_gate) if (_cart is not null and not ReuCartridge) throw new ArgumentException("Migawka C64 cycle nie obsluguje kartridza.", nameof(state));
    }

    public void RestoreState(C64CycleBusState state)
    {
        ValidateState(state);
        lock (_gate)
        {
            if (_cart is not null and not ReuCartridge) throw new InvalidOperationException("Najpierw wyjmij kartridz przed odtworzeniem migawki C64 cycle.");
            state.Ram.CopyTo(_ram, 0);
            state.ColorRam.CopyTo(_colorRam, 0);
            _portDirection = state.PortDirection; _portData = state.PortData;
            _borderColor = state.BorderColor; _backgroundColor = state.BackgroundColor;
            _joystickState = state.JoystickState; _paddlePort1 = state.PaddlePort1; _paddlePort2 = state.PaddlePort2;
            _lightPenButton = state.LightPenButton;
            Volatile.Write(ref _resetRequested, state.ResetRequested ? 1 : 0);
            _frameVersion++;
            CopyFrame();
            _borderColor = state.BorderColor;
            _backgroundColor = state.BackgroundColor;
        }
    }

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
            multicolor1 = (byte)((_vic?.Read((ushort)0x22) ?? 0) & 0x0F);
            multicolor2 = (byte)((_vic?.Read((ushort)0x23) ?? 0) & 0x0F);
            lowerCaseCharset = ((_vic?.Read((ushort)0x18) ?? 0x14) & 0x02) != 0;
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
            _sid.Reset();
            _secondSid?.Reset();
            _cart?.Reset();
            _vic?.Reset();
            Array.Fill(_ram, (byte)0x20, 0x0400, CellCount);
            _frameVersion++;
            CopyFrame();
        }
    }

    // perf-reviewed 2026-12-02: batched device ticks; blokada tylko gdy jest kartridż (commit 627c1f7, perf(c64)).
    /// <summary>Taktuje urzadzenia poza VIC i CIA (te sa taktowane z petli maszyny, bo VIC steruje procesorem).</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        _keyboard.Advance(cycles);
        _sid.Advance(cycles);
        _secondSid?.Advance(cycles);
        Cassette?.Advance(cycles);
        if (_cart is not null)
        {
            lock (_gate)
            {
                _cart?.Advance(cycles);
            }
        }
    }

    /// <summary>
    /// BA is low during the CPU cycle in progress. The PLA selects I/O for a read only while BA is high (each of its
    /// I/O read terms holds BA, the write terms do not), so the reads the stopped 6510 repeats never reach a chip.
    /// </summary>
    internal bool BaLow { get; set; }

    private byte ReadIo(uint address)
    {
        if (BaLow) return 0xFF; // the CPU does not take the value of a read it repeats
        if (IsSecondSidAddress(address)) return _secondSid!.Read(address & 0x1F);
        return address switch
        {
            >= 0xD000 and <= 0xD3FF => _vic?.Read((ushort)((address - 0xD000) & 0x3F)) ?? 0xFF,
            >= 0xD400 and <= 0xD7FF => _sid.Read(address - 0xD400),
            >= 0xD800 and <= 0xDBFF => ReadColorRam((ushort)(address - 0xD800)),
            >= 0xDC00 and <= 0xDCFF => _cia1.Read((ushort)(address & 0x0F)),
            >= 0xDD00 and <= 0xDDFF => _cia2.Read((ushort)(address & 0x0F)),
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
                _vic?.Write((ushort)((address - 0xD000) & 0x3F), value);
                if ((address & 0x3F) is 0x11 or 0x12 or 0x16 or 0x18 or 0x20 or 0x21 or 0x22 or 0x23 or 0x24)
                    _frameVersion++;
                break;
            case >= 0xD400 and <= 0xD7FF: _sid.Write(address - 0xD400, value); break;
            case >= 0xD800 and <= 0xDBFF:
                _colorRam[(address - 0xD800) & 0x03FF] = (byte)(value & 0x0F);
                _frameVersion++;
                break;
            case >= 0xDC00 and <= 0xDCFF: _cia1.Write((ushort)(address & 0x0F), value); break;
            case >= 0xDD00 and <= 0xDDFF: _cia2.Write((ushort)(address & 0x0F), value); _frameVersion++; break;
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
            : (JoystickButtons)(((_joystickState >> ((port - 1) * 8)) & 0x1F) | (GetPaddle(port).Button ? (int)JoystickButtons.Fire : 0)
                | (port == 1 && Volatile.Read(ref _lightPenButton) != 0 ? (int)JoystickButtons.Fire : 0));

    public bool TriggerLightPenAtVisiblePixel(int x, int y)
    {
        if (x is < 0 or >= C64VicIIFrameRenderer.VisibleWidth || y < 0) return false;
        if (y >= _borderGeometry.OutputHeight(_vicProfile) || _vic is null) return false;
        var rasterX = _borderGeometry.Wrap(_borderGeometry.LineStartDot + _borderGeometry.VisibleCropStart(C64VicIIFrameRenderer.VisibleWidth) + x);
        var rasterY = (_borderGeometry.VisibleFirstLine(_vicProfile) + y) % _vicProfile.LinesPerFrame;
        return _vic.LatchLightPen(rasterX, rasterY);
    }

    public void SetLightPenButton(bool pressed) => Interlocked.Exchange(ref _lightPenButton, pressed ? 1 : 0);

    public void SetPaddle(int port, PaddleState state)
    {
        var packed = PackPaddle(state);
        if (port == 1) Interlocked.Exchange(ref _paddlePort1, packed);
        else if (port == 2) Interlocked.Exchange(ref _paddlePort2, packed);
        else throw new ArgumentOutOfRangeException(nameof(port));
        UpdatePaddleInput(_cia1.PortAPins);
    }

    public PaddleState GetPaddle(int port) => port switch
    {
        1 => UnpackPaddle(Volatile.Read(ref _paddlePort1)),
        2 => UnpackPaddle(Volatile.Read(ref _paddlePort2)),
        _ => throw new ArgumentOutOfRangeException(nameof(port))
    };

    private void UpdatePaddleInput(byte portAPins)
    {
        var selected = ((portAPins >> 6) & 0x03) switch
        {
            1 => GetPaddle(1),
            2 => GetPaddle(2),
            _ => PaddleState.Disconnected
        };
        _sid.SetPotentiometerInput(selected.X, selected.Y);
    }

    private static int PackPaddle(PaddleState state) => state.X | (state.Y << 8) | (state.Button ? 1 << 16 : 0);
    private static PaddleState UnpackPaddle(int value) => new((byte)value, (byte)(value >> 8), (value & (1 << 16)) != 0);

    private void CopyFrame()
    {
        var vic = _vic;
        var registers = vic?.Read((ushort)0x18) ?? 0x14;
        var screenBase = ((registers >> 4) & 0x0F) * 0x400;
        var extendedColor = vic is not null && (vic.Read((ushort)0x11) & 0x40) != 0;
        var multicolor = vic is not null && (vic.Read((ushort)0x16) & 0x10) != 0;
        var defaultBackground = (byte)((vic?.Read((ushort)0x21) ?? 6) & 0x0F);
        for (var index = 0; index < CellCount; index++)
        {
            var code = ReadVicMemoryLocked((ushort)(screenBase + index));
            var color = _colorRam[index];
            _codes[index] = code;
            _colors[index] = _colorRam[index];
            _cellModes[index] = extendedColor ? (byte)2 : multicolor && (color & 0x08) != 0 ? (byte)1 : (byte)0;
            _cellBackgrounds[index] = extendedColor
                ? (byte)((vic?.Read((ushort)(0x21 + (code >> 6))) ?? 0) & 0x0F)
                : defaultBackground;
        }
        _borderColor = (byte)((vic?.Read((ushort)0x20) ?? 14) & 0x0F);
        _backgroundColor = defaultBackground;
    }

    private bool IsScreenRamAddress(uint address)
    {
        var bank = VicBank * 0x4000;
        if (address < bank || address >= bank + 0x4000) return false;
        var vicAddress = (int)(address - bank);
        if (bank is 0 or 0x8000 && vicAddress is >= 0x1000 and < 0x2000) return false;
        var screenBase = (((_vic?.Read((ushort)0x18) ?? 0x14) >> 4) & 0x0F) * 0x400;
        return ((vicAddress - screenBase) & 0x3FFF) < CellCount;
    }

    private byte ReadVicMemoryLocked(ushort address)
    {
        var vicAddress = (ushort)(address & 0x3FFF);
        var bank = VicBank;
        if (_cart is { Game: true, Exrom: false })
            return (vicAddress & 0x3000) == 0x3000 ? _cart.ReadRomh((ushort)(0x1000 | (vicAddress & 0x0FFF))) : _ram[(bank * 0x4000) + vicAddress];
        if (bank is 0 or 2 && vicAddress is >= 0x1000 and < 0x2000)
            return _chargen[vicAddress - 0x1000];
        return _ram[(bank * 0x4000) + vicAddress];
    }
}
