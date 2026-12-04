using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>Display modes of the MCGA, told apart by the registers the way the IBM hardware does it (see <see cref="McgaAdapter"/>).</summary>
public enum McgaMode
{
    /// <summary>Modes 0-3: text, 8x16 character box (320x400 or 640x400), buffer at B8000h.</summary>
    Text,
    /// <summary>Modes 4 and 5: 320x200, 4 colours, buffer at B8000h (even and odd scan lines 2000h apart).</summary>
    Cga320x200x4,
    /// <summary>Mode 6: 640x200, 2 colours, buffer at B8000h.</summary>
    Cga640x200x2,
    /// <summary>Mode 11h: 640x480, 2 colours, linear buffer at A0000h (38400 bytes).</summary>
    Mcga640x480x2,
    /// <summary>Mode 13h: 320x200, 256 colours, linear buffer at A0000h (64000 bytes).</summary>
    Mcga320x200x256,
}

/// <summary>
/// The video subsystem of the IBM PS/2 Model 25 and 30 (video memory controller gate array, video formatter gate array, 64 KiB of video
/// memory, 256 x 18-bit palette with three 6-bit DACs). Every register below follows IBM PS/2 Model 25 Technical Reference (June 1987),
/// "Video Subsystem" (the "TR" in the comments, page numbers 1-xx printed in the manual). The PDF text has the "D" of 3Dx often scanned as
/// "0" ("hex 308" is 3D8h, "hex 304" is 3D4h).
/// <para>
/// The mode is told apart as on the real board, not by an invented encoding: mode 13h = memory controller index 10h bit 0 together with
/// extended mode control (3DDh) bit 2; mode 11h = index 10h bit 1; mode 6 = 3D8h bit 4; modes 4/5 = 3D8h bit 1; else text (TR 1-49, 1-50,
/// 1-54, 1-56; initialization values TR figures 1-49 and 1-50). Vertical timing registers (indexes 00h-07h, 09h) are stored and read
/// back, but the picture geometry follows the mode ("the hardware calculates the correct value based on the mode selected", TR 1-45, 1-46).
/// </para>
/// <para>
/// What the TR does not say and this adapter does not do: the source of the IRQ2 line (the interrupt control register is stored, status bit
/// 6 reads 0), the font self-load (index 12h bit 7 reads 0 at once, the host text font is used), 40-column and 80-column text on 320x400 /
/// 640x400 other than doubling cells, monochrome display summing ("sums the colors", TR 1-38; the sense bits report a colour display) and
/// the PEL mask ("mask operations are not supported on the Type 8525", TR 1-60: the register reads back but is not applied).
/// </para>
/// </summary>
// perf-reviewed 2026-12-04: nothing runs per CPU cycle except Advance (one add, no lock, no allocation). Port and memory access of the
// adapter allocate nothing; memory access takes no lock (single bytes, the display only needs a coherent-enough picture). Off by default:
// PcBus holds a null reference then (one extra null check per bus operation, measured in the commit message of the core change).
public sealed class McgaAdapter : IPcDacDisplay, IPortMapped
{
    public const int Columns = 80;
    public const int Rows = 25;
    public const int VramSize = 0x10000;
    public const int DacEntries = 256;
    /// <summary>Video memory window of modes 11h and 13h (64 KiB, TR Figure 1-29: PEL bytes from A0000h).</summary>
    public const uint GraphicsStart = 0xA0000;
    public const uint GraphicsEnd = 0xB0000;
    /// <summary>Character/attribute and CGA graphics window (TR Figures 1-27, 1-28, 1-52: B8000h-BFFFFh).</summary>
    public const uint TextStart = 0xB8000;
    public const uint TextEnd = 0xC0000;
    /// <summary>Offset of the B8000h window in the 64 KiB memory: the font self-load area is A0000h-A7FFFh (TR Figure 1-52), the text buffer takes the other half.</summary>
    public const int TextWindowOffset = 0x8000;

    private const int TextCellCount = Columns * Rows;
    private const int TextWindowMask = 0x7FFF;
    private const int CgaPlaneStep = 0x2000;
    // Memory controller registers (TR 1-45): 22 data registers; index register has bits 0-5.
    private const int RegModeControl = 0x10;
    private const int RegInterruptControl = 0x11;
    private const int RegSyncPolarity = 0x12;
    private const int RegisterCount = 0x40;

    private readonly object _gate = new();
    private readonly byte[] _vram = new byte[VramSize];
    private readonly byte[] _regs = new byte[RegisterCount];
    private readonly byte[] _dac = new byte[DacEntries * 3];
    private readonly byte[] _cells = new byte[TextCellCount];
    private readonly ushort[] _attributes = new ushort[TextCellCount];
    private long _frameVersion;
    private long _clock;
    private byte _index;
    private byte _cgaMode;
    private byte _borderControl;
    private byte _extendedMode;
    private byte _pelMask;
    private byte _dacWriteIndex;
    private byte _dacReadIndex;
    private int _dacComponent;
    private bool _dacReadCycle;

    public McgaAdapter() => ResetState();

    public string Name => "IBM PS/2 MCGA";

    /// <summary>
    /// 3C6h-3C9h palette (TR 1-53), 3D4h/3D5h memory controller (TR 1-44), 3D8h-3DFh video formatter (TR 1-53). The VGA ports 3C0h-3C5h and 3CAh-3CFh
    /// are not decoded: the MCGA has no sequencer, graphics controller or attribute controller.
    /// </summary>
    public IReadOnlyList<PortRange> Ports => [new(0x3C6, 0x3C9), new(0x3D4, 0x3DF)];

    public long FrameVersion => Volatile.Read(ref _frameVersion);
    public ReadOnlySpan<byte> TextCells { get { lock (_gate) { RefreshText(); return _cells; } } }
    public ReadOnlySpan<ushort> Attributes { get { lock (_gate) { RefreshText(); return _attributes; } } }
    int IMachineDisplay.Columns => Columns;
    int IMachineDisplay.Rows => Rows;

    /// <summary>CGA mode control 3D8h (TR Figure 1-42).</summary>
    public byte ModeControl { get { lock (_gate) return _cgaMode; } }
    /// <summary>CGA border control 3D9h (TR Figure 1-43).</summary>
    public byte BorderControl { get { lock (_gate) return _borderControl; } }
    /// <summary>Extended mode control 3DDh (TR Figure 1-46).</summary>
    public byte ExtendedModeControl { get { lock (_gate) return _extendedMode; } }
    /// <summary>The PEL mask as written (kept, not applied: TR 1-60).</summary>
    public byte PelMask { get { lock (_gate) return _pelMask; } }
    /// <summary>Raw memory controller data register (the value stored by 3D5h, not the computed read of index 10h).</summary>
    public byte Register(int index) { lock (_gate) return _regs[index & (RegisterCount - 1)]; }

    public McgaMode Mode { get { lock (_gate) return CurrentMode; } }
    public bool IsGraphics { get { lock (_gate) return CurrentMode != McgaMode.Text; } }
    bool IPcGraphicsDisplay.IsWideText { get { lock (_gate) return CurrentMode == McgaMode.Text && (_cgaMode & 1) == 0; } }

    /// <summary>Raster lines of the picture on the monitor: 480 for mode 11h, else 400 (TR 1-37: polarity of vertical sync selects 480 or 400 lines).</summary>
    public int ScanLines { get { lock (_gate) return CurrentMode == McgaMode.Mcga640x480x2 ? 480 : 400; } }

    /// <summary>Character box height of text modes (TR 1-37: 8x16).</summary>
    public static int CharacterHeight => 16;

    public int RasterWidth { get { lock (_gate) return Width(CurrentMode); } }
    public int RasterHeight { get { lock (_gate) return Height(CurrentMode); } }

    private static int Width(McgaMode mode) => mode is McgaMode.Mcga320x200x256 or McgaMode.Cga320x200x4 ? 320 : 640;

    private static int Height(McgaMode mode) => mode switch { McgaMode.Mcga640x480x2 => 480, McgaMode.Mcga320x200x256 or McgaMode.Cga320x200x4 or McgaMode.Cga640x200x2 => 200, _ => 400 };

    private McgaMode CurrentMode =>
        (_regs[RegModeControl] & 0x01) != 0 && (_extendedMode & 0x04) != 0 ? McgaMode.Mcga320x200x256 // 1-49: bit 0 "selects mode 13" with 3DDh bit 2 set
        : (_regs[RegModeControl] & 0x02) != 0 ? McgaMode.Mcga640x480x2                                 // 1-49: bit 1 "selects mode 11"
        : (_cgaMode & 0x10) != 0 ? McgaMode.Cga640x200x2                                               // 1-54: 3D8h bit 4 "selects mode 6"
        : (_cgaMode & 0x02) != 0 ? McgaMode.Cga320x200x4                                               // 1-54: 3D8h bit 1 "selects modes 4 and 5"
        : McgaMode.Text;

    /// <summary>The address belongs to the MCGA: the 64 KiB window A0000h-AFFFFh or the character/CGA window B8000h-BFFFFh.</summary>
    public static bool Owns(uint address) => address is >= GraphicsStart and < GraphicsEnd or >= TextStart and < TextEnd;

    public byte ReadMemory(uint address) => TryMap(address, out int offset) ? _vram[offset] : (byte)0xFF;

    public void WriteMemory(uint address, byte value)
    {
        if (!TryMap(address, out int offset) || _vram[offset] == value) return;
        _vram[offset] = value;
        Interlocked.Increment(ref _frameVersion);
    }

    private static bool TryMap(uint address, out int offset)
    {
        if (address is >= GraphicsStart and < GraphicsEnd) { offset = (int)(address - GraphicsStart); return true; }
        if (address is >= TextStart and < TextEnd) { offset = TextWindowOffset + (int)(address - TextStart); return true; }
        offset = 0;
        return false;
    }

    public byte In(ushort port)
    {
        lock (_gate)
        {
            return port switch
            {
                0x3C6 => _pelMask,                                  // 1-60 PEL mask
                0x3C7 => (byte)(_dacReadCycle ? 3 : 0),             // 1-60 Figure 1-47: 00 = write cycle, 11 = read cycle
                0x3C8 => _dacWriteIndex,                            // 1-60 colour palette address
                0x3C9 => ReadDac(),                                 // 1-61
                0x3D4 => _index,                                    // 1-44 index register
                0x3D5 => ReadRegister(),
                0x3D8 => _cgaMode,
                0x3D9 => _borderControl,
                0x3DA => ReadStatus(),
                0x3DD => (byte)(_extendedMode & 0x7F),              // 1-56: bit 7 = 0, a readable DAC is installed
                _ => 0xFF,                                          // 3DBh, 3DCh, 3DEh, 3DFh reserved
            };
        }
    }

    public void Out(ushort port, byte value)
    {
        lock (_gate)
        {
            switch (port)
            {
                case 0x3C6: _pelMask = value; return;
                case 0x3C7: _dacReadIndex = value; _dacComponent = 0; _dacReadCycle = true; return;
                case 0x3C8: _dacWriteIndex = value; _dacComponent = 0; _dacReadCycle = false; return;
                case 0x3C9: WriteDac(value); break;
                case 0x3D4: _index = (byte)(value & 0x3F); return;
                case 0x3D5: WriteRegister(value); break;
                case 0x3D8: _cgaMode = (byte)(value & 0x3F); break;       // bits 7,6 reserved (1-54)
                case 0x3D9: _borderControl = (byte)(value & 0x3F); break; // bits 7,6 reserved (1-55)
                case 0x3DD: _extendedMode = (byte)(value & 0x04); break;  // only bit 2 (256 colours) is a control bit (1-56)
                default: return;
            }
            Interlocked.Increment(ref _frameVersion);
        }
    }

    public void Reset()
    {
        lock (_gate) ResetState();
    }

    /// <summary>Clocks of the base PC clock (4.77 MHz); they place the beam for the status register.</summary>
    public void Advance(long cycles) => _clock += cycles;

    private void ResetState()
    {
        Array.Clear(_vram);
        Array.Clear(_regs);
        Array.Clear(_dac);
        _index = 0;
        // State BIOS leaves for mode 3 (TR Figures 1-49, 1-50, 1-51); power-on values themselves are not in the TR.
        _regs[0x01] = 0x27;                 // 1-45: "loaded with a value of hex 27"
        _regs[RegModeControl] = 0x18;       // clock + compatibility (modes 0-3)
        _regs[RegInterruptControl] = 0x30;  // IRQ2 disabled, latch not held
        _regs[RegSyncPolarity] = 0x46;
        _cgaMode = 0x29;                    // mode 3: 80x25, blink, video on
        _borderControl = 0x30;
        _extendedMode = 0;
        _pelMask = 0xFF;                    // 1-60: initialized to FF
        _dacWriteIndex = 0;
        _dacReadIndex = 0;
        _dacComponent = 0;
        _dacReadCycle = false;
        for (int index = 0; index < TextCellCount; index++)
        {
            _vram[TextWindowOffset + index * 2] = (byte)' ';
            _vram[TextWindowOffset + index * 2 + 1] = 0x07;
        }

        LoadCompatibilityPalette();
        Interlocked.Increment(ref _frameVersion);
    }

    // Figure 1-51: the 16-colour compatibility initialization of palette addresses 0-15. The rest of the palette is loaded by the BIOS and has no documented power-on value (zeros here).
    private static ReadOnlySpan<byte> CompatibilityPalette =>
    [
        0x00, 0x00, 0x00, 0x00, 0x00, 0x2A, 0x00, 0x2A, 0x00, 0x00, 0x2A, 0x2A,
        0x2A, 0x00, 0x00, 0x2A, 0x00, 0x2A, 0x2A, 0x15, 0x00, 0x2A, 0x2A, 0x2A,
        0x15, 0x15, 0x15, 0x15, 0x15, 0x3F, 0x15, 0x3F, 0x15, 0x15, 0x3F, 0x3F,
        0x3F, 0x15, 0x15, 0x3F, 0x15, 0x3F, 0x3F, 0x3F, 0x15, 0x3F, 0x3F, 0x3F,
    ];

    private void LoadCompatibilityPalette() => CompatibilityPalette.CopyTo(_dac);

    // ---- memory controller registers (TR 1-44 ... 1-53) ----

    private byte ReadRegister()
    {
        int index = _index;
        switch (index)
        {
            case RegModeControl: return ReadModeControl();
            case RegInterruptControl: return (byte)(_regs[index] & 0xBF);   // bit 6 IRQ2 status: no interrupt source is modelled
            case RegSyncPolarity:
                // 1-51, 1-52: with interrupt control bit 7 set the Display Sense register is read at index 12h (Figure 1-41: 10 = analog colour display).
                if ((_regs[RegInterruptControl] & 0x80) != 0) return DisplaySense;
                return (byte)(_regs[index] & 0x7F);                          // bit 7 reads 0 once the load has finished (instantly here)
            default: return index <= 0x14 || index == 0x20 ? _regs[index] : (byte)0xFF;
        }
    }

    /// <summary>Monitor sense bits at index 12h (Figure 1-41; the rows of the OCR'd table read 00 reserved, 01 monochrome, 10 colour, 11 no display).</summary>
    public const byte DisplaySense = 0x02;

    private void WriteRegister(byte value)
    {
        int index = _index;
        // 1-48: Inhibit Write (bit 7 of index 10h) blocks writes to the horizontal and vertical registers (indexes 00h-07h).
        if (index <= 0x07 && (_regs[RegModeControl] & 0x80) != 0) return;
        if (index is > 0x14 and not 0x20) return;
        _regs[index] = value;
    }

    /// <summary>Read side of index 10h (TR Figure 1-38): the circuit returns calculated signals, not what was written.</summary>
    private byte ReadModeControl()
    {
        McgaMode mode = CurrentMode;
        bool wide = mode switch { McgaMode.Text => (_cgaMode & 1) != 0, McgaMode.Mcga320x200x256 or McgaMode.Cga320x200x4 => false, _ => true };
        int value = (_cgaMode & 0x01) << 7;                                       // bit 7: state of 3D8h bit 0 (80x25)
        if (wide) value |= 0x20;                                                  // bit 5: clock not divided by 2, 640 PELs wide
        value |= _regs[RegModeControl] & 0x10;                                    // bit 4: dot clock 25.175 MHz
        if (mode == McgaMode.Text) value |= 0x08;                                 // bit 3: alpha mode
        if (mode is McgaMode.Cga320x200x4 or McgaMode.Cga640x200x2 or McgaMode.Mcga320x200x256) value |= 0x04; // bit 2: double-scanned
        if (mode == McgaMode.Mcga640x480x2) value |= 0x02;                        // bit 1: mode 11
        if (mode == McgaMode.Mcga320x200x256) value |= 0x01;                      // bit 0: mode 13
        return (byte)value;
    }

    /// <summary>
    /// Status 3DAh (TR 1-56, Figure 1-45): bit 0 = -display enable (1 while blanked), bit 3 = vertical sync. The TR gives no line counts of the
    /// frame; the standard 31.5 kHz timings are used: 449 lines at 70 Hz (400-line modes, sync at lines 412-413), 525 lines at 60 Hz (mode 11h, sync at 490-491).
    /// </summary>
    private byte ReadStatus()
    {
        bool lines480 = CurrentMode == McgaMode.Mcga640x480x2;
        int lines = lines480 ? 525 : 449;
        long frame = PcMachine.ClockHz / (lines480 ? 60 : 70);
        long position = _clock % frame;
        long line = position * lines / frame;
        long inLine = position * lines % frame * 100 / frame;
        int visible = lines480 ? 480 : 400;
        bool vsync = line >= visible + 12 && line < visible + 14;
        bool blank = line >= visible || inLine >= 80 || (_cgaMode & 0x08) == 0;
        return (byte)((blank ? 0x01 : 0) | (vsync ? 0x08 : 0));
    }

    // ---- palette (TR 1-56 ... 1-61) ----

    private byte ReadDac()
    {
        byte value = _dac[_dacReadIndex * 3 + _dacComponent];
        if (++_dacComponent == 3) { _dacComponent = 0; _dacReadIndex++; }
        return value;
    }

    private void WriteDac(byte value)
    {
        _dac[_dacWriteIndex * 3 + _dacComponent] = (byte)(value & 0x3F);   // Figure 1-48: bits 7,6 not used
        if (++_dacComponent == 3) { _dacComponent = 0; _dacWriteIndex++; }
    }

    public void CopyDacPaletteTo(Span<uint> argb)
    {
        if (argb.Length != DacEntries) throw new ArgumentException("The DAC has 256 entries.", nameof(argb));
        lock (_gate)
        {
            for (int index = 0; index < DacEntries; index++)
                argb[index] = 0xFF000000u | (Expand(_dac[index * 3]) << 16) | (Expand(_dac[index * 3 + 1]) << 8) | Expand(_dac[index * 3 + 2]);
        }
    }

    /// <summary>6 bits per component to 8 bits (0 to 0, 63 to 255).</summary>
    private static uint Expand(byte value) => (uint)((value << 2) | (value >> 4));

    // ---- picture ----

    public long CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != TextCellCount) throw new ArgumentException("The buffer must hold 2000 cells.", nameof(destination));
        lock (_gate) { RefreshText(); _cells.CopyTo(destination); return _frameVersion; }
    }

    public long CopyAttributesTo(Span<ushort> destination)
    {
        if (destination.Length != TextCellCount) throw new ArgumentException("The buffer must hold 2000 attributes.", nameof(destination));
        lock (_gate) { RefreshText(); _attributes.CopyTo(destination); return _frameVersion; }
    }

    public long CopyFrameTo(Span<byte> cells, Span<ushort> attributes)
    {
        if (cells.Length != TextCellCount) throw new ArgumentException("The buffer must hold 2000 cells.", nameof(cells));
        if (attributes.Length != TextCellCount) throw new ArgumentException("The buffer must hold 2000 attributes.", nameof(attributes));
        lock (_gate) { RefreshText(); _cells.CopyTo(cells); _attributes.CopyTo(attributes); return _frameVersion; }
    }

    /// <summary>
    /// Text (TR Figure 1-23): character byte, attribute byte; attribute bits 7-4 = background palette address, 3-0 = foreground (Figure 1-24).
    /// 3D8h bit 5 = blink (else bit 7 selects backgrounds 8-15). Start of screen (indexes 0Ch/0Dh) counts cells. 40 columns: each cell twice.
    /// </summary>
    private void RefreshText()
    {
        bool enabled = (_cgaMode & 0x08) != 0;
        bool text40 = (_cgaMode & 1) == 0;
        bool blink = (_cgaMode & 0x20) != 0;
        int start = ((_regs[0x0C] << 8) | _regs[0x0D]) & 0x3FFF;
        for (int index = 0; index < TextCellCount; index++)
        {
            if (!enabled) { _cells[index] = (byte)' '; _attributes[index] = 0; continue; }
            int source = text40 ? index / Columns * (Columns / 2) + index % Columns / 2 : index;
            int address = TextWindowOffset + (((start + source) * 2) & TextWindowMask);
            _cells[index] = _vram[address];
            byte attribute = _vram[address + 1];
            _attributes[index] = blink ? (ushort)((attribute & 0x7F) | ((attribute & 0x80) != 0 ? PcVideo.BlinkAttributeBit : 0)) : attribute;
        }
    }

    /// <summary>Palette addresses of the picture: the indexes go straight to the DAC (<see cref="CopyDacPaletteTo"/>).</summary>
    public long CopyGraphicsFrameTo(Span<byte> indices)
    {
        lock (_gate)
        {
            McgaMode mode = CurrentMode;
            if (mode == McgaMode.Text || (_cgaMode & 0x08) == 0 || indices.Length != Width(mode) * Height(mode))
            {
                indices.Clear();
                return _frameVersion;
            }

            switch (mode)
            {
                case McgaMode.Mcga320x200x256: _vram.AsSpan(0, indices.Length).CopyTo(indices); break;        // Figure 1-29: one byte per PEL
                case McgaMode.Mcga640x480x2: DecodeMono(indices, 480, static y => y * 80); break;            // 38400 bytes, linear
                case McgaMode.Cga640x200x2: DecodeMono(indices, 200, static y => TextWindowOffset + (y & 1) * CgaPlaneStep + (y >> 1) * 80); break;
                default: DecodeFourColours(indices); break;
            }

            return _frameVersion;
        }
    }

    /// <summary>
    /// Modes 6 and 11h (TR 1-41, 1-54): one bit per PEL, most significant bit first; background palette address 00h; foreground = address
    /// 07h when the B&amp;W bit (3D8h bit 2) is 1, else the border colour of 3D9h bits 3-0.
    /// </summary>
    private void DecodeMono(Span<byte> indices, int height, Func<int, int> rowOffset)
    {
        byte foreground = (_cgaMode & 0x04) != 0 ? (byte)7 : (byte)(_borderControl & 0x0F);
        for (int y = 0; y < height; y++)
        {
            int source = rowOffset(y);
            Span<byte> line = indices.Slice(y * 640, 640);
            for (int column = 0; column < 80; column++)
            {
                byte value = _vram[(source + column) & 0xFFFF];
                for (int bit = 0; bit < 8; bit++) line[column * 8 + bit] = (value & (0x80 >> bit)) != 0 ? foreground : (byte)0;
            }
        }
    }

    /// <summary>
    /// Modes 4 and 5 (TR Figures 1-25, 1-44): two bits per PEL, even scan lines at B8000h, odd at BA000h. Colour 0 = border colour (3D9h bits 3-0);
    /// colours 1-3 = palette address 2n (colour set 0) or 2n+1 (colour set 1, 3D9h bit 5), plus 8 when intensified (3D9h bit 4).
    /// The TR does not give the B&amp;W bit (3D8h bit 2) an effect in modes 4 and 5, so it has none here.
    /// </summary>
    private void DecodeFourColours(Span<byte> indices)
    {
        int set = (_borderControl >> 5) & 1;
        int intensity = (_borderControl & 0x10) != 0 ? 8 : 0;
        Span<byte> map = stackalloc byte[4];
        map[0] = (byte)(_borderControl & 0x0F);
        for (int color = 1; color <= 3; color++) map[color] = (byte)(color * 2 + set + intensity);
        for (int y = 0; y < 200; y++)
        {
            int source = TextWindowOffset + (y & 1) * CgaPlaneStep + (y >> 1) * 80;
            Span<byte> line = indices.Slice(y * 320, 320);
            for (int column = 0; column < 80; column++)
            {
                byte value = _vram[source + column];
                for (int pixel = 0; pixel < 4; pixel++) line[column * 4 + pixel] = map[(value >> (6 - pixel * 2)) & 3];
            }
        }
    }
}
