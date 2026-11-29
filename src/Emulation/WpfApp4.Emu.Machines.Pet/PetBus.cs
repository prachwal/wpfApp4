using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Machines.Pet.Ieee;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>
/// Magistrala PET-a: RAM, pamięć ekranu pod 8000h, ROM-y BASIC/EDIT/KERNAL, PIA1 (klawiatura, kaseta, EOI), PIA2 (IEEE-488),
/// VIA 6522 (IEEE-488 + CB1 od stacji) oraz CRTC 6545 w modelach 4000/8000. Obraz (40/80 x 25 znaków) powstaje z pamięci ekranu
/// i generatora znaków na stałej klatce 640x450 (40 kolumn: piksel 2x2, 80 kolumn: 1x2); przerwanie 50/60 Hz idzie na CB1 PIA1, jak na płycie.
/// </summary>
public sealed class PetBus : IBus, IDevice, IMachineFrameDisplay<PetFrame>, IAudioStreamSource
{
    public const ushort Pia1Address = 0xE810;
    public const ushort Pia2Address = 0xE820;
    public const ushort ViaAddress = 0xE840;
    public const ushort CrtcAddress = 0xE880;
    public const ushort EditorRomStart = 0xE000;
    public const ushort KernalRomStart = 0xF000;

    /// <summary>Rejestr banków pamięci rozszerzenia 8x96 - tylko zapis, pod FFF0h.</summary>
    public const ushort ExpansionRegisterAddress = 0xFFF0;

    private readonly PetModel _model;
    private readonly byte[] _ram;
    private readonly byte[] _videoRam;
    private readonly byte[] _basicRom;
    private readonly byte[] _editorRom;
    private readonly byte[] _kernalRom;
    private readonly byte[] _characters;
    private readonly byte[] _alternateCharacters;
    private readonly uint[] _palette = new uint[2];
    private uint[] _frame;
    private byte[] _textCells;
    private readonly object _gate = new();
    private long _frameVersion;
    private long _refreshRemainder;
    private bool _retrace;
    private byte _expansionRegister;
    private bool _cassette1MotorOn;
    private bool _cassette2MotorOn;

    public PetBus(PetModel model, PetRomSet roms, PetKeyboard keyboard, PetIeeeBus? ieee = null, ReadOnlyMemory<byte> alternateCharacters = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(roms);
        ArgumentNullException.ThrowIfNull(keyboard);
        var error = roms.Validate(model);
        if (error is not null) throw new ArgumentException(error, nameof(roms));
        _model = model;
        Keyboard = keyboard;
        Ieee = ieee;
        _ram = new byte[model.RamBytes];
        _videoRam = new byte[model.VideoRamBytes];
        _basicRom = roms.Basic.ToArray();
        _editorRom = roms.Editor.ToArray();
        _kernalRom = roms.Kernal.ToArray();
        _characters = roms.Characters.ToArray();
        _alternateCharacters = alternateCharacters.IsEmpty ? _characters : alternateCharacters.ToArray();
        if (_alternateCharacters.Length != PetRomSet.CharactersSize)
            throw new ArgumentException("Drugi generator znaków musi mieć 2 KiB.", nameof(alternateCharacters));
        _frame = new uint[CanvasWidth * CanvasHeight];
        _textCells = new byte[Columns * Rows];
        _palette[0] = 0xFF001100; // tło: ciemna zieleń PET-a
        _palette[1] = 0xFF33FF66; // znak: jasna zieleń
        Pia1 = new Pia6820();
        Pia2 = new Pia6820();
        Via = new Via6522();
        Via.PortBInput = 0xFF;
        UserPort = new PetUserPort(Via);
        Speaker = new PetSpeaker(model.ClockHz);
        Crtc = model.HasCrtc ? new Crtc6545() : null;
        Pia1.PortAOutput += value => Keyboard.SelectRow(value);
        Keyboard.SelectRow(0);
        Pia1.Cb2OutputChanged += UpdateCassette1Motor;
        Via.PortBOutputChanged += _ => UpdateCassette2Motor();
        Via.Cb2OutputChanged += Speaker.SetOutput;
        ConfigureCrtc(); // stan układu po włączeniu zasilania (rejestr R1/R6/R12/R13 jak w VICE)
        WireIeee();
    }

    /// <summary>
    /// IEEE-488 jak na płycie: DIO na PIA2 (port A odczyt, port B zapis), DAV/NRFD/NDAC/ATN na VIA 6522,
    /// EOI wchodzi na PIA1 PA7. Bez podłączonego napędu KERNAL dostaje "DEVICE NOT PRESENT".
    /// </summary>
    private void WireIeee()
    {
        if (Ieee is null) return;
        // PIA2: DIO (port A odczyt surowy, port B zapis), NDAC = CA2, DAV = CB2, ATN = CA1 (wejście).
        Pia2.PortBOutput += value => Ieee.WriteData(value);
        Pia2.Cb2OutputChanged += level => Ieee.SetControllerDav(!level);
        Pia2.Ca2OutputChanged += level => Ieee.SetControllerNdac(!level);
        // VIA 6522: NRFD = PB1, ATN = PB2 (oba aktywne nisko), PB5 = display enable, PB7/6/0 = wejścia.
        Via.PortBOutputChanged += value =>
        {
            Ieee.SetAtn((value & 0x04) == 0);
            Ieee.SetControllerNrfd((value & 0x02) == 0);
        };
    }

    public string Name => "PET bus";

    public PetModel Model => _model;

    public PetKeyboard Keyboard { get; }

    public Pia6820 Pia1 { get; }

    public Pia6820 Pia2 { get; }

    public Via6522 Via { get; }

    public PetUserPort UserPort { get; }

    public PetSpeaker Speaker { get; }

    public Crtc6545? Crtc { get; }

    /// <summary>Magistrala IEEE-488 (napędy dysków); null, gdy maszyna działa bez niej.</summary>
    public PetIeeeBus? Ieee { get; }

    /// <summary>Stan linii EOI IEEE-488 czytany przez PIA1 (bit 6 portu A).</summary>
    public bool EoiIn { get; set; }

    /// <summary>Stan rejestru FFF0h (tylko modele z rozszerzeniem, np. 8096); 0 = konfiguracja jak 8032.</summary>
    public byte ExpansionRegister => _expansionRegister;

    /// <summary>Czy model ma pamięć rozszerzenia bankowaną przez FFF0h (8096: 96 KiB).</summary>
    public bool HasExpansionMemory => _ram.Length > 0x8000;

    public int SampleRate => Speaker.SampleRate;

    public int ReadSamples(Span<short> destination) => Speaker.ReadSamples(destination);

    /// <summary>Odczyt dla debuggera: bez kasowania flag układów i bez ruszania magistrali IEEE-488.</summary>
    public byte Peek(ushort address)
    {
        if (MapRam(address) < 0)
        {
            if (address is >= Pia1Address and < Pia1Address + 4)
            {
                PreparePia1Inputs();
                return Pia1.Peek((uint)(address - Pia1Address));
            }
            if (address is >= Pia2Address and < Pia2Address + 4) return Pia2.Peek((uint)(address - Pia2Address));
            if (address is >= ViaAddress and < ViaAddress + 0x10) return Via.Peek((uint)(address - ViaAddress));
            if (Crtc is not null && address is >= CrtcAddress and < CrtcAddress + 2)
                return address == CrtcAddress ? Crtc.SelectedRegister : (byte)0xFF;
        }
        return Read(address);
    }

    /// <summary>Stan układów i pamięci ekranu (RAM jest osobną sekcją migawki).</summary>
    public PetBusState CaptureState()
    {
        lock (_gate)
        {
            return new PetBusState(_videoRam.ToArray(), Pia1.CaptureState(), Pia2.CaptureState(), Via.CaptureState(),
                Crtc?.CaptureState(), _expansionRegister, _retrace, _refreshRemainder, _cassette1MotorOn);
        }
    }

    /// <summary>Przywraca stan. Magistrala IEEE-488 wraca do spoczynku: transmisja trwająca w chwili zapisu przepada.</summary>
    public void RestoreState(PetBusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Video is null || state.Video.Length != _videoRam.Length || (state.Crtc is null) != (Crtc is null))
            throw new ArgumentException("Stan nie pasuje do tego modelu PET-a.", nameof(state));
        lock (_gate) state.Video.CopyTo(_videoRam, 0);
        Pia1.RestoreState(state.Pia1);
        Pia2.RestoreState(state.Pia2);
        if (state.Crtc is not null) Crtc!.RestoreState(state.Crtc);
        Ieee?.Reset();
        Via.RestoreState(state.Via); // ustawia też linie IEEE-488 i głośnik
        _expansionRegister = state.ExpansionRegister;
        _retrace = state.Retrace;
        _refreshRemainder = state.RefreshRemainder;
        _cassette1MotorOn = state.Cassette1MotorOn;
        UpdateCassette2Motor();
        Keyboard.SelectRow((byte)(state.Pia1.Ora & state.Pia1.Ddra));
        Interlocked.Increment(ref _frameVersion);
    }

    /// <summary>Kopia pamięci RAM (migawka); pamięć ekranu jest osobno.</summary>
    public byte[] ReadRamSnapshot() => _ram.ToArray();

    public void WriteRamSnapshot(ReadOnlySpan<byte> ram)
    {
        if (ram.Length != _ram.Length) throw new ArgumentException("RAM w migawce ma inny rozmiar niż w tym modelu.", nameof(ram));
        ram.CopyTo(_ram);
    }

    /// <summary>Kaseta: poziom odczytu taśmy (CA1 PIA1).</summary>
    public bool CassetteRead { get; set; }

    /// <summary>Czy w magnetofonie 1 lub 2 jest wciśnięty klawisz; czujnik zwiera wtedy PA4 lub PA5 PIA1 do masy.</summary>
    public Func<bool> Cassette1KeyDown { get; set; } = static () => false;

    public Func<bool> Cassette2KeyDown { get; set; } = static () => false;

    public bool Cassette1MotorOn => _cassette1MotorOn;

    public bool Cassette2MotorOn => _cassette2MotorOn;

    public bool CassetteWriteLevel => (Via.Peek(0) & 0x08) != 0;

    public void SetCassette1Read(bool level)
    {
        CassetteRead = level;
        Pia1.SetCa1(level);
    }

    public void SetCassette2Read(bool level) => Via.SetCb1(level);

    public void PulseCassette1Read() { CassetteRead = false; Pia1.SetCa1(true); Pia1.SetCa1(false); }

    public void PulseCassette2Read() { Via.SetCb1(true); Via.SetCb1(false); }

    private void UpdateCassette1Motor(bool level) => _cassette1MotorOn = Pia1.Cb2OutputEnabled && !level;

    private void UpdateCassette2Motor() => _cassette2MotorOn = (Via.Peek(0) & 0x10) == 0;

    /// <summary>Czy procesor ma zgłoszony IRQ (PIA1 50/60 Hz, PIA2 IEEE, VIA).</summary>
    public bool Irq => Pia1.IrqA || Pia1.IrqB || Pia2.IrqA || Pia2.IrqB || Via.Irq;

    public byte Read(uint address)
    {
        address &= 0xFFFF;
        var ram = MapRam(address);
        if (ram >= 0) return _ram[ram];
        if (address >= PetModel.VideoRamStart && address - PetModel.VideoRamStart < (uint)_videoRam.Length)
            return _videoRam[address - PetModel.VideoRamStart];
        if (address >= Pia1Address && address < Pia1Address + 4)
        {
            PreparePia1Inputs();
            return Pia1.Read(address - Pia1Address);
        }
            if (address >= Pia2Address && address < Pia2Address + 4)
            {
                if (Ieee is { } ieee)
                {
                    Pia2.PortAInput = ieee.ReadData();
                    Pia2.SetCa1(ieee.Atn);
                }
                return Pia2.Read(address - Pia2Address);
            }
        if (address >= ViaAddress && address < ViaAddress + 0x10) return Via.Read(address - ViaAddress);
        if (Crtc is not null && address >= CrtcAddress && address < CrtcAddress + 2)
        {
            var crtcIndex = address - CrtcAddress;
            return crtcIndex == 0 ? Crtc.SelectedRegister : Crtc.Read(1);
        }
        if (address >= EditorRomStart && address < EditorRomStart + _editorRom.Length) return _editorRom[address - EditorRomStart];
        if (address >= KernalRomStart) return _kernalRom[address - KernalRomStart];
        if (address >= _model.BasicAddress && address < _model.BasicAddress + _basicRom.Length) return _basicRom[address - _model.BasicAddress];
        return 0xFF;
    }

    public void Write(uint address, byte value)
    {
        address &= 0xFFFF;
        if (address == ExpansionRegisterAddress && HasExpansionMemory)
        {
            // Rejestr jest tylko do zapisu, a zapis przechodzi także do pamięci wybranej poprzednią wartością (jak w VICE).
            var previous = MapRam(address);
            if (previous >= 0 && !IsExpansionWriteProtected(address)) _ram[previous] = value;
            _expansionRegister = value;
            return;
        }
        var ram = MapRam(address);
        if (ram >= 0)
        {
            if (!IsExpansionWriteProtected(address)) _ram[ram] = value;
            return;
        }
        if (address >= PetModel.VideoRamStart && address - PetModel.VideoRamStart < (uint)_videoRam.Length)
        {
            lock (_gate) _videoRam[address - PetModel.VideoRamStart] = value;
            Interlocked.Increment(ref _frameVersion);
            return;
        }
        if (address >= Pia1Address && address < Pia1Address + 4)
        {
            Pia1.Write(address - Pia1Address, value);
            if (address == Pia1Address + 3) UpdateCassette1Motor(Pia1.Cb2);
            return;
        }
        if (address >= Pia2Address && address < Pia2Address + 4) { Pia2.Write(address - Pia2Address, value); return; }
        if (address >= ViaAddress && address < ViaAddress + 0x10)
        {
            Via.Write(address - ViaAddress, value);
            if ((address - ViaAddress) is 0 or 2) UpdateCassette2Motor();
            return;
        }
        if (Crtc is not null && address >= CrtcAddress && address < CrtcAddress + 2)
        {
            // Wybór rejestru trafia do CRTC (on trzyma własny numer rejestru); odczyt zwraca stan z układu.
            Crtc.Write(address - CrtcAddress, value);
            return;
        }
    }

    /// <summary>
    /// Mapowanie pamięci na indeks w <see cref="_ram"/>; -1, gdy adres obsługuje inny układ (ekran, I/O, ROM).
    /// RAM bazowy to 0000h-7FFFh. Modele z rozszerzeniem (8096) mają dodatkowe 64 KiB w czterech bankach po 16 KiB:
    /// przy bit 7 rejestru FFF0h ustawionym okno 8000h-BFFFh pokazuje bank 0 albo 2 (bit 2), a C000h-FFFFh bank 1
    /// albo 3 (bit 3); bit 5 przywraca pod 8000h-8FFFh pamięć ekranu, bit 6 przywraca pod E800h-EFFFh układy I/O
    /// (bez tego BASIC nie dosięgnie PIA/VIA/CRTC). Opis rejestru: PETdoc.txt, implementacja: VICE src/pet/petmem.c.
    /// </summary>
    private int MapRam(uint address)
    {
        if (address < 0x8000) return address < (uint)_ram.Length ? (int)address : -1;
        if (!HasExpansionMemory || (_expansionRegister & 0x80) == 0) return -1;
        if (address < 0xC000)
        {
            if (address < 0x9000 && (_expansionRegister & 0x20) != 0) return -1;
            var bankOffset = (_expansionRegister & 0x04) != 0 ? 0x10000 : 0x8000;
            return bankOffset + (int)(address - 0x8000);
        }
        if (address is >= 0xE800 and < 0xF000 && (_expansionRegister & 0x40) != 0) return -1;
        var highBankOffset = (_expansionRegister & 0x08) != 0 ? 0x14000 : 0xC000;
        return highBankOffset + (int)(address - 0xC000);
    }

    /// <summary>Banki rozszerzenia mają osobne blokady zapisu: bit 0 dla 8000h-BFFFh (bank 0/2), bit 1 dla C000h-FFFFh (bank 1/3).</summary>
    private bool IsExpansionWriteProtected(uint address)
    {
        if (address < 0x8000 || !HasExpansionMemory || (_expansionRegister & 0x80) == 0) return false;
        return address < 0xC000 ? (_expansionRegister & 0x01) != 0 : (_expansionRegister & 0x02) != 0;
    }

    /// <summary>Wejścia PIA1: EOI, kaseta i dioda diagnostyczna (bit 7 zawsze 1) - wyliczane przed każdym dostępem do PIA1.</summary>
    private void PreparePia1Inputs()
    {
        // PA4/PA5 = czujniki klawiszy magnetofonów (0 = wciśnięty), PA6 = EOI IEEE-488 (aktywne nisko),
        // PA7 = 1 (dioda diagnostyczna).
        var value = (byte)0xF0;
        if (Cassette1KeyDown()) value &= 0xEF;
        if (Cassette2KeyDown()) value &= 0xDF;
        if (!EoiIn && Ieee is { Eoi: true }) value &= 0xBF;
        Pia1.PortAInput = value;
        Pia1.PortBInput = Keyboard.ReadColumns();
    }

    public void Reset()
    {
        Array.Clear(_ram);
        lock (_gate) { Array.Clear(_videoRam); Array.Clear(_frame); Array.Clear(_textCells); }
        Pia1.Reset();
        Pia2.Reset();
        Via.Reset();
        UserPort.Reset();
        Speaker.Reset();
        Via.PortBInput = Ieee?.ReadViaPortB(displayOnScreen: true) ?? (byte)0xFF;
        _cassette1MotorOn = _cassette2MotorOn = false;
        Crtc?.Reset();
        Ieee?.Reset();
        _frameVersion = 0;
        _refreshRemainder = 0;
        _retrace = false;
        _expansionRegister = 0;
        ConfigureCrtc();
        Keyboard.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        Pia1.Advance(cycles);
        Pia2.Advance(cycles);
        Via.Advance(cycles);
        Keyboard.Advance(cycles);
        Crtc?.Advance(cycles);
        if (Ieee is { } ieee)
        {
            // VIA PB7/PB6/PB0 to wejścia handshake'u IEEE (DAV, NRFD, NDAC), PB5 = display enable (0 w wygaszaniu).
            Via.PortBInput = ieee.ReadViaPortB(displayOnScreen: !_retrace);
        }
        // Wygaszanie pionowe trwa przez końcową część każdej ramki i idzie na CB1 PIA1 (przerwanie 50/60 Hz, jedno
        // na ramkę, bo PIA reaguje na jedno ze zboczy) oraz na PB5 VIA (display enable).
        var frameCycles = _model.ClockHz / _model.RefreshHz;
        _refreshRemainder = (_refreshRemainder + cycles) % frameCycles;
        var retrace = _refreshRemainder >= frameCycles - (frameCycles / 5);
        if (retrace != _retrace)
        {
            _retrace = retrace;
            Pia1.SetCb1(retrace);
        }
    }

    // --- Obraz ---

    public const int CanvasWidth = 640;
    public const int CanvasHeight = 450;

    private const int MaxRowLines = 9; // KERNAL ustawia 8 albo 9 linii na wiersz; 25 wierszy mieści się w klatce

    /// <summary>Wysokość wiersza w pikselach klatki: rejestr R9 CRTC (linie na wiersz - 1), w 2001 stałe 8 linii.</summary>
    public int RowPixelHeight => 2 * (Crtc is null ? 8 : Math.Clamp(Crtc.RasterLinesPerRow, 8, MaxRowLines));

    /// <summary>Pierwsza linia tekstu w klatce; obraz jest wyśrodkowany w pionie.</summary>
    public int TextTop => (CanvasHeight - (Rows * RowPixelHeight)) / 2;

    public (int Width, int Height) FrameSize => (CanvasWidth, CanvasHeight);

    /// <summary>SuperPET w trybie 6809 przełącza generator na drugie 2 KB: zestawy ASCII i APL.</summary>
    internal bool UseAlternateCharacters { get; set; }

    public int Columns => _model.Columns;

    public int Rows => PetModel.Rows;

    /// <summary>
    /// Wersja obrazu: rośnie przy każdym zapisie pamięci ekranu i przy każdym złożeniu klatki, więc monitor odświeża obraz
    /// (także filtry CRT, które rysują z bieżącego bufora) co ramkę.
    /// </summary>
    public long FrameVersion => Volatile.Read(ref _frameVersion);

    public ReadOnlySpan<byte> TextCells
    {
        get
        {
            lock (_gate)
            {
                _videoRam.AsSpan(0, _textCells.Length).CopyTo(_textCells);
                return _textCells;
            }
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length < CanvasWidth * CanvasHeight) throw new ArgumentException($"Bufor klatki PET musi mieć {CanvasWidth} x {CanvasHeight} pikseli.", nameof(argb));
        lock (_gate)
        {
            ComposeFrame();
            _frame.CopyTo(argb);
            return FrameVersion;
        }
    }

    private void ComposeFrame()
    {
        Array.Fill(_frame, _palette[0]);
        // Szerokość obrazu bierze się z modelu (40/80 kolumn), tak jak `petres.rom_video` w VICE - KERNAL 8032
        // zostawia w R1 wartość 40 mimo 80 kolumn. CRTC daje natomiast liczbę wierszy (R6) i adres startowy
        // pamięci ekranu (R12/R13), czyli sprzętowe przewijanie.
        var rows = Crtc is null ? Rows : Math.Clamp(Crtc.DisplayedRows, 1, Rows);
        var start = Crtc is null ? 0 : Crtc.StartAddress % _videoRam.Length;
        // Skan jest podwojony w pionie, a model 40-kolumnowy także w poziomie: obie szerokości dają ekran tej samej wielkości.
        var scale = CanvasWidth / (Columns * 8);
        var rowHeight = RowPixelHeight;
        var top = TextTop;
        // CA2 układu VIA podaje najstarszy adres generatora znaków: 0 = wielkie litery i grafika, 1 = małe i wielkie.
        var characterSet = Via.Ca2 ? 0x400 : 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                var cell = _videoRam[(start + (row * Columns) + column) % _videoRam.Length];
                var glyph = (UseAlternateCharacters ? _alternateCharacters : _characters).AsSpan(characterSet + ((cell & 0x7F) * 8), 8);
                // Bit 7 kodu ekranowego to inwersja znaku - tak KERNAL rysuje kursor (odwrócona spacja, "mrugający" blok).
                var inverse = (cell & 0x80) != 0;
                for (var line = 0; line < 8; line++)
                {
                    var bits = glyph[line];
                    // Linie ponad ósmą (RA3 z CRTC) są wygaszone, także w inwersji.
                    var offset = (top + (row * rowHeight) + (line * 2)) * CanvasWidth + column * 8 * scale;
                    for (var bit = 0; bit < 8; bit++)
                    {
                        if (((bits & (0x80 >> bit)) != 0) == inverse) continue;
                        var pixels = _frame.AsSpan(offset + bit * scale, scale);
                        pixels.Fill(_palette[1]);
                        _frame.AsSpan(offset + CanvasWidth + bit * scale, scale).Fill(_palette[1]);
                    }
                }
            }
        }
        Interlocked.Increment(ref _frameVersion);
    }

    private void ConfigureCrtc()
    {
        if (Crtc is null) return;
        // PET: 40/80 kolumn po 8 pikseli; wartości z VICE petvideo (R0..R15) dla trybu tekstowego.
        byte[] registers = Columns == 80
            ? [0x6F, 0x50, 0x56, 0x0E, 0x1D, 0x02, 0x19, 0x1C, 0x02, 0x07, 0x06, 0x07, 0x00, 0x00, 0x00, 0x00]
            : [0x71, 0x50, 0x5A, 0x0A, 0x1F, 0x06, 0x19, 0x1C, 0x02, 0x07, 0x06, 0x07, 0x00, 0x00, 0x00, 0x00];
        for (var index = 0; index < registers.Length; index++)
        {
            Crtc.Write(0, (byte)index);
            Crtc.Write(1, registers[index]);
        }
    }
}

/// <summary>Stan <see cref="PetBus"/> w migawce maszyny.</summary>
public sealed record PetBusState(
    byte[] Video, Pia6820StateSnapshot Pia1, Pia6820StateSnapshot Pia2, Via6522State Via, Crtc6545State? Crtc,
    byte ExpansionRegister, bool Retrace, long RefreshRemainder, bool Cassette1MotorOn);
