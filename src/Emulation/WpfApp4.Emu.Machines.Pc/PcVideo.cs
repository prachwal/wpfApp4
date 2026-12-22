using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.Machines.Pc;

public sealed class PcVideo : ICgaGraphicsDisplay, IDevice
{
    public const int Columns = 80;
    public const int Rows = 25;
    public const int MemorySize = 0x4000;
    public const int MonochromeMemorySize = 0x1000;
    public const int HerculesMemorySize = 0x8000;
    public const int HerculesGraphicsWidth = 720;
    public const int HerculesGraphicsHeight = 348;
    public const ushort BlinkAttributeBit = 0x0100;
    public const ushort UnderlineAttributeBit = 0x0200;
    private readonly object _gate = new();
    private readonly byte[] _cgaMemory = new byte[MemorySize];
    private readonly byte[] _monochromeMemory = new byte[HerculesMemorySize];
    private readonly byte[] _cells = new byte[Columns * Rows];
    private readonly ushort[] _attributes = new ushort[Columns * Rows];
    private long _frameVersion;
    private ushort _startAddress;
    private bool _monochromeSelected;
    private bool _cgaVideoEnabled = true;
    private bool _monochromeVideoEnabled = true;
    private bool _cgaBlinkEnabled = true;
    private bool _monochromeBlinkEnabled = true;
    private byte _cgaModeControl = 0x29;   // 3D8h
    private byte _cgaColorSelect = 0x30;   // 3D9h
    private bool _herculesAdapter;
    private bool _herculesGraphicsEnabled;
    private bool _herculesGraphicsMode;
    private Crtc6545? _cgaCrtc;
    private byte[]? _cgaFont;

    public PcVideo() => Reset();

    internal void AttachCgaCrtc(Crtc6545 crtc) => _cgaCrtc = crtc;

    /// <summary>Opcjonalny lokalny ROM znaków CGA, 256 glifów po 8 wierszy.</summary>
    public void SetCgaFont(ReadOnlySpan<byte> font)
    {
        if (font.Length != 256 * 8) throw new ArgumentException("Font CGA musi mieć 2048 bajtów.", nameof(font));
        lock (_gate) { _cgaFont = font.ToArray(); _frameVersion++; }
    }

    public long FrameVersion { get { lock (_gate) return _frameVersion; } }
    public string Name => "IBM PC text video memory";
    public ReadOnlySpan<byte> TextCells => _cells;
    public ReadOnlySpan<ushort> Attributes => _attributes;
    int IMachineDisplay.Columns => Columns;
    int IMachineDisplay.Rows => Rows;

    public byte Read(uint offset)
    {
        lock (_gate) return offset < MemorySize ? _cgaMemory[offset] : (byte)0xFF;
    }

    // perf-reviewed 2026-12-22: CGA text writes via PcBus.Write × 1 M, Release best of 5: 59–67 -> 62–75 ms, 0 B; variable across paired runs.
    public void Write(uint offset, byte value)
    {
        lock (_gate)
        {
            if (offset >= MemorySize) return;
            SelectAdapter(false);
            if (_cgaMemory[offset] == value) return;
            _cgaMemory[offset] = value;
            if (CgaGraphicsActive || TweakedCgaText) _frameVersion++;
            else if (offset < MonochromeMemorySize) UpdateVisibleCell((int)offset / 2);
        }
    }

    public byte ReadMonochrome(uint offset)
    {
        lock (_gate) return offset < MonochromeMemorySize ? _monochromeMemory[offset] : (byte)0xFF;
    }

    public void ConfigureHercules(bool enabled)
    {
        lock (_gate)
        {
            _herculesAdapter = enabled;
            _herculesGraphicsEnabled = false;
            _herculesGraphicsMode = false;
        }
    }

    public byte ReadHerculesMemory(uint offset)
    {
        lock (_gate) return _herculesAdapter && offset < HerculesMemorySize && (offset < MonochromeMemorySize || _herculesGraphicsEnabled) ? _monochromeMemory[offset] : (byte)0xFF;
    }

    public void WriteHerculesMemory(uint offset, byte value)
    {
        lock (_gate)
        {
            if (!_herculesAdapter || offset >= HerculesMemorySize || (offset >= MonochromeMemorySize && !_herculesGraphicsEnabled)) return;
            if (_monochromeMemory[offset] == value) return;
            _monochromeMemory[offset] = value;
            if (_herculesGraphicsMode) _frameVersion++;
            else UpdateVisibleCell((int)offset / 2);
        }
    }

    public void SetHerculesConfiguration(byte value)
    {
        lock (_gate)
        {
            if (!_herculesAdapter) return;
            _herculesGraphicsEnabled = (value & 0x01) != 0;
            if (!_herculesGraphicsEnabled && _herculesGraphicsMode)
            {
                _herculesGraphicsMode = false;
                for (var index = 0; index < _cells.Length; index++) LoadVisibleCell(index);
            }
            _frameVersion++;
        }
    }

    public void SetHerculesMode(bool graphics)
    {
        lock (_gate)
        {
            graphics &= _herculesAdapter && _herculesGraphicsEnabled;
            if (_herculesGraphicsMode == graphics) return;
            _herculesGraphicsMode = graphics;
            for (var index = 0; index < _cells.Length; index++) LoadVisibleCell(index);
            _frameVersion++;
        }
    }

    public void WriteMonochrome(uint offset, byte value)
    {
        lock (_gate)
        {
            if (offset >= MonochromeMemorySize) return;
            SelectAdapter(true);
            if (_monochromeMemory[offset] == value) return;
            _monochromeMemory[offset] = value;
            UpdateVisibleCell((int)offset / 2);
        }
    }

    public void SelectAdapter(bool monochrome)
    {
        SelectAdapter(monochrome, _startAddress);
    }

    public void SelectAdapter(bool monochrome, ushort startAddress)
    {
        lock (_gate)
        {
            var changed = _monochromeSelected != monochrome;
            _monochromeSelected = monochrome;
            var selectedStartAddress = (ushort)(startAddress & (SelectedTextMemorySize / 2 - 1));
            changed |= _startAddress != selectedStartAddress;
            _startAddress = selectedStartAddress;
            if (!changed) return;
            for (var index = 0; index < _cells.Length; index++)
                LoadVisibleCell(index);
            _frameVersion++;
        }
    }

    public void SetStartAddress(ushort address)
    {
        lock (_gate)
        {
            _startAddress = (ushort)(address & (SelectedTextMemorySize / 2 - 1));
            for (var index = 0; index < _cells.Length; index++)
                LoadVisibleCell(index);
            _frameVersion++;
        }
    }

    public void SetVideoEnabled(bool monochrome, bool enabled)
    {
        lock (_gate)
        {
            ref var adapterEnabled = ref (monochrome ? ref _monochromeVideoEnabled : ref _cgaVideoEnabled);
            if (adapterEnabled == enabled) return;
            adapterEnabled = enabled;
            if (_monochromeSelected == monochrome) _frameVersion++;
        }
    }

    public void SetCgaBlinkEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_cgaBlinkEnabled == enabled) return;
            _cgaBlinkEnabled = enabled;
            if (_monochromeSelected) return;
            for (var index = 0; index < _cells.Length; index++)
                LoadVisibleCell(index);
            _frameVersion++;
        }
    }

    public void SetMonochromeBlinkEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_monochromeBlinkEnabled == enabled) return;
            _monochromeBlinkEnabled = enabled;
            if (!_monochromeSelected) return;
            for (var index = 0; index < _cells.Length; index++)
                LoadVisibleCell(index);
            _frameVersion++;
        }
    }

    /// <summary>Rejestr trybu karty CGA (3D8h): bit 1 = grafika, bit 2 = czarno-białe, bit 4 = 640×200.</summary>
    public void SetCgaMode(byte value)
    {
        lock (_gate)
        {
            if (_cgaModeControl == value) return;
            var wasGraphics = CgaGraphicsActive;
            var wasText40 = Text40;
            _cgaModeControl = value;
            if ((wasGraphics && !CgaGraphicsActive) || wasText40 != Text40)
            {
                // Back to text or a 40/80 column switch: cells written meanwhile were not tracked.
                for (var index = 0; index < _cells.Length; index++) LoadVisibleCell(index);
            }
            if (!_monochromeSelected) _frameVersion++;
        }
    }

    /// <summary>Rejestr wyboru koloru CGA (3D9h): bity 0–3 tło/kolor, bit 4 intensywność, bit 5 paleta 320×200.</summary>
    public void SetCgaColorSelect(byte value)
    {
        lock (_gate)
        {
            if (_cgaColorSelect == value) return;
            _cgaColorSelect = value;
            if (CgaGraphicsActive || TweakedCgaText) _frameVersion++;
        }
    }

    /// <inheritdoc/>
    public bool IsGraphics
    {
        get { lock (_gate) return GraphicsActive || TweakedCgaText; }
    }

    int IPcGraphicsDisplay.RasterWidth { get { lock (_gate) return _herculesGraphicsMode ? HerculesGraphicsWidth : ICgaGraphicsDisplay.GraphicsWidth; } }
    int IPcGraphicsDisplay.RasterHeight { get { lock (_gate) return _herculesGraphicsMode ? HerculesGraphicsHeight : ICgaGraphicsDisplay.GraphicsHeight; } }

    /// <inheritdoc/>
    public long CopyGraphicsFrameTo(Span<byte> indices)
    {
        lock (_gate)
        {
            var width = _herculesGraphicsMode ? HerculesGraphicsWidth : ICgaGraphicsDisplay.GraphicsWidth;
            var height = _herculesGraphicsMode ? HerculesGraphicsHeight : ICgaGraphicsDisplay.GraphicsHeight;
            if (indices.Length != width * height) throw new ArgumentException($"Bufor musi zawierać {width}×{height} indeksów.", nameof(indices));
            if ((!GraphicsActive && !TweakedCgaText) || (!_herculesGraphicsMode && !_cgaVideoEnabled) || (_herculesGraphicsMode && !_monochromeVideoEnabled))
            {
                indices.Clear();
                return _frameVersion;
            }
            if (TweakedCgaText) DecodeTweakedCgaText(indices);
            else if (_herculesGraphicsMode) DecodeHerculesGraphics(indices);
            else DecodeGraphics(indices);
            return _frameVersion;
        }
    }

    public long CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != _cells.Length) throw new ArgumentException("Bufor musi zawierać 2000 komórek.", nameof(destination));
        lock (_gate)
        {
            if (SelectedVideoEnabled) _cells.CopyTo(destination);
            else destination.Fill((byte)' ');
            return _frameVersion;
        }
    }

    public long CopyAttributesTo(Span<ushort> destination)
    {
        if (destination.Length != _attributes.Length) throw new ArgumentException("Bufor musi zawierać 2000 atrybutów.", nameof(destination));
        lock (_gate)
        {
            if (SelectedVideoEnabled) _attributes.CopyTo(destination);
            else destination.Clear();
            return _frameVersion;
        }
    }

    public long CopyFrameTo(Span<byte> cells, Span<ushort> attributes)
    {
        if (cells.Length != _cells.Length) throw new ArgumentException("Bufor musi zawierać 2000 komórek.", nameof(cells));
        if (attributes.Length != _attributes.Length) throw new ArgumentException("Bufor musi zawierać 2000 atrybutów.", nameof(attributes));
        lock (_gate)
        {
            if (SelectedVideoEnabled)
            {
                _cells.CopyTo(cells);
                _attributes.CopyTo(attributes);
            }
            else
            {
                cells.Fill((byte)' ');
                attributes.Clear();
            }
            return _frameVersion;
        }
    }

    /// <summary>Migawka pamięci i rejestrów karty do zapisu stanu.</summary>
    public PcVideoState CaptureState()
    {
        lock (_gate)
        {
            return new PcVideoState((byte[])_cgaMemory.Clone(), (byte[])_monochromeMemory.Clone(), _startAddress, _monochromeSelected,
                _cgaVideoEnabled, _monochromeVideoEnabled, _cgaBlinkEnabled, _monochromeBlinkEnabled, _cgaModeControl, _cgaColorSelect,
                _herculesAdapter, _herculesGraphicsEnabled, _herculesGraphicsMode);
        }
    }

    /// <summary>
    /// Przywraca stan z <see cref="CaptureState"/>. Konfiguracja karty (MDA/Hercules) musi być ta sama co przy zapisie;
    /// komórki tekstowe są odbudowywane z pamięci, a wersja klatki rośnie, żeby ekran się odświeżył.
    /// </summary>
    public void RestoreState(PcVideoState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.HerculesAdapter != _herculesAdapter) throw new System.IO.InvalidDataException("Stan wideo pochodzi z innej karty (CGA/MDA/Hercules).");
        if (state.CgaMemory.Length != _cgaMemory.Length || state.MonochromeMemory.Length != _monochromeMemory.Length)
            throw new System.IO.InvalidDataException("Stan wideo ma złą długość pamięci.");
        lock (_gate)
        {
            state.CgaMemory.CopyTo(_cgaMemory, 0);
            state.MonochromeMemory.CopyTo(_monochromeMemory, 0);
            _startAddress = state.StartAddress;
            _monochromeSelected = state.MonochromeSelected;
            _cgaVideoEnabled = state.CgaVideoEnabled;
            _monochromeVideoEnabled = state.MonochromeVideoEnabled;
            _cgaBlinkEnabled = state.CgaBlinkEnabled;
            _monochromeBlinkEnabled = state.MonochromeBlinkEnabled;
            _cgaModeControl = state.CgaModeControl;
            _cgaColorSelect = state.CgaColorSelect;
            _herculesGraphicsEnabled = state.HerculesGraphicsEnabled;
            _herculesGraphicsMode = state.HerculesGraphicsMode;
            for (var index = 0; index < _cells.Length; index++) LoadVisibleCell(index);
            _frameVersion++;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_cgaMemory);
            Array.Clear(_monochromeMemory);
            Array.Fill(_cells, (byte)' ');
            Array.Fill(_attributes, (ushort)0x07);
            _startAddress = 0;
            _monochromeSelected = false;
            _cgaVideoEnabled = true;
            _monochromeVideoEnabled = true;
            _cgaBlinkEnabled = true;
            _monochromeBlinkEnabled = true;
            _cgaModeControl = 0x29;
            _cgaColorSelect = 0x30;
            _herculesAdapter = false;
            _herculesGraphicsEnabled = false;
            _herculesGraphicsMode = false;
            InitializeTextMemory(_cgaMemory);
            InitializeTextMemory(_monochromeMemory);
            _frameVersion++;
        }
    }

    public void Advance(long cycles) { }

    private byte[] SelectedMemory => _monochromeSelected ? _monochromeMemory : _cgaMemory;
    private int SelectedTextMemorySize => _monochromeSelected ? MonochromeMemorySize : MemorySize;
    private bool SelectedVideoEnabled => _monochromeSelected ? _monochromeVideoEnabled : _cgaVideoEnabled;

    /// <summary>Tryb tekstowy 40×25 (3D8h bit 0 = 0): każda komórka zajmuje dwie kolumny siatki 80×25.</summary>
    bool IPcGraphicsDisplay.IsWideText
    {
        get { lock (_gate) return !CgaGraphicsActive && Text40; }
    }

    private bool Text40 => !_monochromeSelected && (_cgaModeControl & 0x03) == 0;

    private bool CgaGraphicsActive => !_monochromeSelected && (_cgaModeControl & 0x02) != 0;
    private bool GraphicsActive => _herculesGraphicsMode || CgaGraphicsActive;
    private bool TweakedCgaText => !_monochromeSelected && !CgaGraphicsActive && _cgaCrtc is { } crtc &&
        (crtc.RasterLinesPerRow != 8 || crtc.DisplayedRows != Rows);

    // Text rows may be shorter than a glyph. CGA fetches the corresponding ROM scanline,
    // so DDh/DEh can provide two independently coloured halves in the 160x100 mode.
    private void DecodeTweakedCgaText(Span<byte> indices)
    {
        var crtc = _cgaCrtc!;
        var cellWidth = Text40 ? 16 : 8;
        var height = crtc.RasterLinesPerRow;
        indices.Fill((byte)(_cgaColorSelect & 0x0F));
        for (var y = 0; y < ICgaGraphicsDisplay.GraphicsHeight && y / height < crtc.DisplayedRows; y++)
        {
            var row = y / height;
            var glyphRow = y % height;
            for (var column = 0; column < crtc.DisplayedColumns && column * cellWidth < ICgaGraphicsDisplay.GraphicsWidth; column++)
            {
                var address = (crtc.StartAddress + row * crtc.DisplayedColumns + column) & 0x1FFF;
                var character = _cgaMemory[address * 2];
                var attribute = _cgaMemory[address * 2 + 1];
                var bits = glyphRow >= 8 ? (byte)0 : _cgaFont is { } font ? font[character * 8 + glyphRow] : character switch
                {
                    0xDD => 0xF0, 0xDE => 0x0F, 0xDB => 0xFF, _ => 0
                };
                var foreground = (byte)(attribute & 0x0F);
                var background = (byte)((attribute >> 4) & (_cgaBlinkEnabled ? 7 : 15));
                for (var x = 0; x < cellWidth; x++)
                    indices[y * ICgaGraphicsDisplay.GraphicsWidth + column * cellWidth + x] =
                        (bits & (0x80 >> (x * 8 / cellWidth))) != 0 ? foreground : background;
            }
        }
    }

    private void DecodeHerculesGraphics(Span<byte> indices)
    {
        for (var y = 0; y < HerculesGraphicsHeight; y++)
        {
            var bank = (y & 3) * 0x2000;
            var source = bank + (y >> 2) * 90;
            var line = indices.Slice(y * HerculesGraphicsWidth, HerculesGraphicsWidth);
            for (var column = 0; column < 90; column++)
            {
                var bits = _monochromeMemory[source + column];
                for (var bit = 0; bit < 8; bit++) line[column * 8 + bit] = (bits & (0x80 >> bit)) == 0 ? (byte)0 : (byte)1;
            }
        }
    }

    // Indeksy RGBI kolorów 1–3 w trybie 320×200: paleta 0 (zielony, czerwony, brązowy), paleta 1 (cyjan, magenta, biały), tryb czarno-biały (cyjan, czerwony, biały).
    private static readonly byte[][] Palettes320 = [[2, 4, 6], [3, 5, 7], [3, 4, 7]];

    /// <summary>Dekoduje 16 KiB VRAM do rastra 640×200 indeksów RGBI: linie parzyste w banku 0000h, nieparzyste w 2000h, po 80 bajtów na linię.</summary>
    private void DecodeGraphics(Span<byte> indices)
    {
        var width = ICgaGraphicsDisplay.GraphicsWidth;
        var hires = (_cgaModeControl & 0x10) != 0;
        var background = _cgaColorSelect & 0x0F;
        var intensity = (_cgaColorSelect & 0x10) != 0 ? 8 : 0;
        var palette = Palettes320[(_cgaModeControl & 0x04) != 0 ? 2 : (_cgaColorSelect >> 5) & 1];
        Span<byte> map = stackalloc byte[4];
        map[0] = (byte)background;
        for (var color = 1; color <= 3; color++) map[color] = (byte)(palette[color - 1] | intensity);
        var foreground = (byte)(_cgaColorSelect & 0x0F);

        for (var y = 0; y < ICgaGraphicsDisplay.GraphicsHeight; y++)
        {
            var source = ((y & 1) * 0x2000) + ((y >> 1) * 80);
            var line = indices.Slice(y * width, width);
            for (var column = 0; column < 80; column++)
            {
                var value = _cgaMemory[source + column];
                if (hires)
                {
                    for (var bit = 0; bit < 8; bit++) line[(column * 8) + bit] = (value & (0x80 >> bit)) != 0 ? foreground : (byte)0;
                }
                else
                {
                    for (var pixel = 0; pixel < 4; pixel++)
                    {
                        var color = map[(value >> (6 - (pixel * 2))) & 3];
                        var x = ((column * 4) + pixel) * 2;
                        line[x] = color;
                        line[x + 1] = color;
                    }
                }
            }
        }
    }

    private static void InitializeTextMemory(byte[] memory)
    {
        for (var index = 0; index < memory.Length / 2; index++)
        {
            memory[index * 2] = (byte)' ';
            memory[index * 2 + 1] = 0x07;
        }
    }

    private void UpdateVisibleCell(int address)
    {
        var frameIndex = (address - _startAddress) & (SelectedTextMemorySize / 2 - 1);
        if (Text40)
        {
            if (frameIndex >= Columns / 2 * Rows) return;
            frameIndex = (frameIndex / (Columns / 2) * Columns) + (frameIndex % (Columns / 2) * 2);
            LoadVisibleCell(frameIndex);
            LoadVisibleCell(frameIndex + 1);
            _frameVersion++;
            return;
        }
        if (frameIndex >= _cells.Length) return;
        LoadVisibleCell(frameIndex);
        _frameVersion++;
    }

    private void LoadVisibleCell(int frameIndex)
    {
        var text40 = Text40;
        var source = text40 ? frameIndex / Columns * (Columns / 2) + (frameIndex % Columns / 2) : frameIndex;
        var address = (_startAddress + source) & (SelectedTextMemorySize / 2 - 1);
        var character = SelectedMemory[address * 2];
        _cells[frameIndex] = character;   // 40 kolumn: komórka jest powielona w obu kolumnach, a wyświetlacz rozciąga glif (IsWideText)
        _attributes[frameIndex] = NormalizeAttribute(SelectedMemory[address * 2 + 1]);
    }

    private ushort NormalizeAttribute(byte attribute)
    {
        if (!_monochromeSelected)
        {
            if (!_cgaBlinkEnabled) return attribute;
            return (ushort)((attribute & 0x7F) | ((attribute & 0x80) != 0 ? BlinkAttributeBit : 0));
        }

        // MDA: bity 0–2 = 000 oznaczają czarny pierwszy plan (00h/08h niewidoczny, 70h/78h wideo odwrócone); intensywność (bit 3) tylko dla niezerowych.
        var foreground = (attribute & 0x07) == 0 ? (ushort)0x00 : (attribute & 0x08) != 0 ? (ushort)0x0F : (ushort)0x07;
        var backgroundMask = _monochromeBlinkEnabled ? 0x07 : 0x0F;
        var background = (ushort)(((attribute >> 4) & backgroundMask) << 4);
        var normalized = (ushort)(foreground | background);
        if (_monochromeBlinkEnabled && (attribute & 0x80) != 0) normalized |= BlinkAttributeBit;
        if ((attribute & 0x07) == 0x01) normalized |= UnderlineAttributeBit;
        return normalized;
    }
}
