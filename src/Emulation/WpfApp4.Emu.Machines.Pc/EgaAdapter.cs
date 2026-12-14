using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pc;

public sealed record EgaAdapterState(
    byte[] Sequencer, byte[] GraphicsController, byte[] AttributeController, byte[] Crtc,
    byte[][] Planes, byte[] Latches, byte[] TextCells, ushort[] TextAttributes,
    long Clock, byte SequencerIndex, byte GraphicsIndex, byte AttributeIndex, byte CrtcIndex,
    byte MiscellaneousOutput, bool AttributeDataPhase, bool VideoEnabled);

/// <summary>Rejestry I/O adaptera IBM EGA. Pamięć i dekodowanie obrazu obsługuje osobna warstwa.</summary>
[SuppressMessage("Design", "CA1051", Justification = "Pola pamięci karty na gorącej ścieżce renderowania.")]
// perf-todo: T12.02 kopia z wpf-app; ReadMemory/WriteMemory działają per bajt tylko przy zainstalowanej karcie EGA (poza nią koszt to jedno porównanie w PcBus). Brak pomiaru przed/po; cel: benchmark jak PcBusPerformance.
public class EgaAdapter : IPcGraphicsDisplay, IPortMapped
{
    public const int Columns = 80;
    public const int Rows = 25;
    public const uint ApertureStart = 0xA0000;
    public const uint ApertureEnd = 0xC0000;
    private const int PlaneSize = 0x10000;
    // Chronione: VgaAdapter dziedziczy po tym adapterze i używa tych samych rejestrów oraz pamięci planarnej.
    protected readonly byte[] _sequencer = new byte[5];
    protected readonly byte[] _graphicsController = new byte[9];
    protected readonly byte[] _attributeController = new byte[0x15];
    protected readonly byte[] _crtc = new byte[0x19];
    protected readonly byte[][] _planes = [new byte[PlaneSize], new byte[PlaneSize], new byte[PlaneSize], new byte[PlaneSize]];
    protected readonly byte[] _latches = new byte[4];
    protected readonly Func<byte>? _status1;
    protected readonly byte[] _textCells = new byte[Columns * Rows];
    protected readonly ushort[] _textAttributes = new ushort[Columns * Rows];
    protected long _frameVersion;
    protected long _clock;
    protected byte _sequencerIndex;
    protected byte _graphicsIndex;
    protected byte _attributeIndex;
    protected byte _crtcIndex;
    protected byte _miscellaneousOutput;
    protected bool _attributeDataPhase;
    protected bool _videoEnabled;

    public EgaAdapter(Func<byte>? status1 = null)
    {
        _status1 = status1;
        ResetRegisters(); // nie Reset(): wirtualny Reset podklasy użyłby jeszcze niezainicjowanych pól
    }

    public virtual string Name => "IBM EGA registers";

    public EgaAdapterState CaptureState() => new(
        (byte[])_sequencer.Clone(), (byte[])_graphicsController.Clone(), (byte[])_attributeController.Clone(), (byte[])_crtc.Clone(),
        _planes.Select(static plane => (byte[])plane.Clone()).ToArray(), (byte[])_latches.Clone(),
        (byte[])_textCells.Clone(), (ushort[])_textAttributes.Clone(), _clock, _sequencerIndex, _graphicsIndex,
        _attributeIndex, _crtcIndex, _miscellaneousOutput, _attributeDataPhase, _videoEnabled);

    public static void ValidateState(EgaAdapterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Sequencer is null || state.GraphicsController is null || state.AttributeController is null || state.Crtc is null
            || state.Planes is null || state.Planes.Any(static plane => plane is null || plane.Length != PlaneSize) || state.Latches is null
            || state.TextCells is null || state.TextAttributes is null
            || state.Sequencer.Length != 5 || state.GraphicsController.Length != 9 || state.AttributeController.Length != 0x15 || state.Crtc.Length != 0x19
            || state.Planes.Length != 4 || state.Latches.Length != 4 || state.TextCells.Length != Columns * Rows || state.TextAttributes.Length != Columns * Rows
            || state.Clock < 0 || state.SequencerIndex > 7 || state.GraphicsIndex > 0x0F || state.AttributeIndex > 0x1F || state.CrtcIndex > 0x1F)
            throw new InvalidDataException("Stan EGA ma nieprawidłowy rozmiar lub rejestry.");
    }

    public void RestoreState(EgaAdapterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state);
        state.Sequencer.CopyTo(_sequencer, 0);
        state.GraphicsController.CopyTo(_graphicsController, 0);
        state.AttributeController.CopyTo(_attributeController, 0);
        state.Crtc.CopyTo(_crtc, 0);
        for (var i = 0; i < _planes.Length; i++) state.Planes[i].CopyTo(_planes[i], 0);
        state.Latches.CopyTo(_latches, 0);
        state.TextCells.CopyTo(_textCells, 0);
        state.TextAttributes.CopyTo(_textAttributes, 0);
        _clock = state.Clock;
        _sequencerIndex = state.SequencerIndex;
        _graphicsIndex = state.GraphicsIndex;
        _attributeIndex = state.AttributeIndex;
        _crtcIndex = state.CrtcIndex;
        _miscellaneousOutput = state.MiscellaneousOutput;
        _attributeDataPhase = state.AttributeDataPhase;
        _videoEnabled = state.VideoEnabled;
        _frameVersion++;
    }

    /// <summary>Rejestry atrybutów/sequencera/grafiki (3C0h–3CFh), CRTC (3D4h/3D5h) i status (3DAh).</summary>
    IReadOnlyList<PortRange> IPortMapped.Ports => [new(0x3C0, 0x3CF), new(0x3D4, 0x3D5), new(0x3DA, 0x3DA)];

    public virtual long FrameVersion => _frameVersion;
    public ReadOnlySpan<byte> TextCells => _textCells;
    public ReadOnlySpan<ushort> Attributes => _textAttributes;
    int IMachineDisplay.Columns => Columns;
    int IMachineDisplay.Rows => Rows;
    public bool IsGraphics => (_graphicsController[6] & 1) != 0;
    public virtual int GraphicsWidth => Math.Clamp((_crtc[1] + 1) * 8, 1, 640);
    public virtual int GraphicsHeight => Math.Clamp(_crtc[0x12] + 1 + ((_crtc[7] & 0x02) << 7) + ((_crtc[7] & 0x40) << 3), 1, 350);
    int IPcGraphicsDisplay.RasterWidth => GraphicsWidth;
    int IPcGraphicsDisplay.RasterHeight => GraphicsHeight;

    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Nazwa In zgodna z IPortMapped.In i z resztą magistrali I/O (PcBus.In).")]
    public virtual byte In(ushort port) => port switch
    {
        0x3C1 => ReadRegister(_attributeController, _attributeIndex),
        // Bit 4 = przełącznik konfiguracji wybrany bitami 2-3 Misc Output; 1001b = EGA podstawowa z monitorem 5154 (80x25, 350 linii).
        0x3C2 => (byte)(((0x9 >> ((_miscellaneousOutput >> 2) & 3)) & 1) != 0 ? 0xFF : 0xEF),
        0x3C4 => _sequencerIndex,
        0x3C5 => ReadRegister(_sequencer, _sequencerIndex),
        0x3CC => _miscellaneousOutput,
        0x3CE => _graphicsIndex,
        0x3CF => ReadRegister(_graphicsController, _graphicsIndex),
        0x3D4 => _crtcIndex,
        0x3D5 => ReadRegister(_crtc, _crtcIndex),
        0x3DA => ReadStatus1(),
        0x3C3 => (byte)(_videoEnabled ? 1 : 0),
        _ => 0xFF
    };

    public virtual void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0x3C0:
                if (_attributeDataPhase)
                    WriteRegister(_attributeController, _attributeIndex, value);
                else
                {
                    _attributeIndex = (byte)(value & 0x1F);
                    _videoEnabled = (value & 0x20) != 0;
                }
                _attributeDataPhase = !_attributeDataPhase;
                _frameVersion++;
                break;
            case 0x3C2: _miscellaneousOutput = value; _frameVersion++; break;
            case 0x3C3: _videoEnabled = (value & 1) != 0; _frameVersion++; break;
            case 0x3C4: _sequencerIndex = (byte)(value & 7); break;
            case 0x3C5: WriteRegister(_sequencer, _sequencerIndex, value); _frameVersion++; break;
            case 0x3CE: _graphicsIndex = (byte)(value & 0x0F); break;
            case 0x3CF: WriteRegister(_graphicsController, _graphicsIndex, value); _frameVersion++; break;
            case 0x3D4: _crtcIndex = (byte)(value & 0x1F); break;
            case 0x3D5: WriteRegister(_crtc, _crtcIndex, value); _frameVersion++; break;
        }
    }

    public virtual byte ReadMemory(uint address)
    {
        if (!TryMapAddress(address, out var offset)) return 0xFF;
        if (!IsGraphics)
        {
            var plane = (int)(offset & 1);
            var textOffset = (int)(offset >> 1);
            return textOffset < PlaneSize ? _planes[plane][textOffset] : (byte)0xFF;
        }

        for (var plane = 0; plane < 4; plane++) _latches[plane] = _planes[plane][offset];
        if ((_graphicsController[5] & 0x08) == 0)
            return _latches[_graphicsController[4] & 3];

        var compare = _graphicsController[2];
        var care = _graphicsController[7];
        byte result = 0xFF;
        for (var plane = 0; plane < 4; plane++)
        {
            if ((care & (1 << plane)) == 0) continue;
            var expected = (compare & (1 << plane)) != 0 ? (byte)0xFF : (byte)0;
            result &= (byte)~(_latches[plane] ^ expected);
        }
        return result;
    }

    public virtual void WriteMemory(uint address, byte value)
    {
        if (!TryMapAddress(address, out var offset)) return;
        if (!IsGraphics)
        {
            var plane = (int)(offset & 1);
            var textOffset = (int)(offset >> 1);
            if (textOffset >= PlaneSize || (_sequencer[2] & (1 << plane)) == 0) return;
            _planes[plane][textOffset] = value;
            if (textOffset < _textCells.Length)
            {
                if (plane == 0) _textCells[textOffset] = value;
                else _textAttributes[textOffset] = value;
            }
            _frameVersion++;
            return;
        }

        var mode = _graphicsController[5] & 3;
        var rotate = _graphicsController[3] & 7;
        var rotated = (byte)((value >> rotate) | (value << (8 - rotate)));
        var logicalOperation = (_graphicsController[3] >> 3) & 3;
        var bitMask = _graphicsController[8];
        var setReset = _graphicsController[0];
        var enableSetReset = _graphicsController[1];
        for (var plane = 0; plane < 4; plane++)
        {
            if ((_sequencer[2] & (1 << plane)) == 0) continue;
            byte source;
            byte mask = bitMask;
            switch (mode)
            {
                case 1:
                    _planes[plane][offset] = _latches[plane];
                    continue;
                case 2:
                    source = (value & (1 << plane)) != 0 ? (byte)0xFF : (byte)0;
                    break;
                case 3:
                    source = (setReset & (1 << plane)) != 0 ? (byte)0xFF : (byte)0;
                    mask &= rotated;
                    break;
                default:
                    source = (enableSetReset & (1 << plane)) != 0
                        ? (setReset & (1 << plane)) != 0 ? (byte)0xFF : (byte)0
                        : rotated;
                    break;
            }

            source = ApplyLogicalOperation(source, _latches[plane], logicalOperation);
            _planes[plane][offset] = (byte)((source & mask) | (_latches[plane] & ~mask));
        }
        _frameVersion++;
    }

    public long CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != _textCells.Length) throw new ArgumentException("Bufor musi zawierać 2000 komórek.", nameof(destination));
        var version = _frameVersion;
        _textCells.CopyTo(destination);
        return version;
    }

    public long CopyAttributesTo(Span<ushort> destination)
    {
        if (destination.Length != _textAttributes.Length) throw new ArgumentException("Bufor musi zawierać 2000 atrybutów.", nameof(destination));
        var version = _frameVersion;
        _textAttributes.CopyTo(destination);
        return version;
    }

    public long CopyFrameTo(Span<byte> cells, Span<ushort> attributes)
    {
        if (cells.Length != _textCells.Length) throw new ArgumentException("Bufor musi zawierać 2000 komórek.", nameof(cells));
        if (attributes.Length != _textAttributes.Length) throw new ArgumentException("Bufor musi zawierać 2000 atrybutów.", nameof(attributes));
        var version = _frameVersion;
        _textCells.CopyTo(cells);
        _textAttributes.CopyTo(attributes);
        return version;
    }

    public virtual long CopyGraphicsFrameTo(Span<byte> indices)
    {
        if (indices.Length != GraphicsWidth * GraphicsHeight)
            throw new ArgumentException("Bufor musi odpowiadać rozdzielczości ustawionej w rejestrach CRTC.", nameof(indices));
        var version = _frameVersion; // przed renderowaniem (patrz VgaAdapter.CopyGraphicsFrameTo)
        indices.Clear();
        if (!IsGraphics || !_videoEnabled) return version;

        var width = GraphicsWidth;
        var height = GraphicsHeight;
        var cgaMonitor = height <= 200; // tryby 200-liniowe (0Dh/0Eh): monitor pracuje jak CGA (RGBI), patrz CgaMonitorColor
        // Adres startowy (CRTC 0Ch/0Dh), pitch (13h, w słowach; 0 = szerokość/8 jak w prostych programach), linia porównania (18h + bit 8 w 7)
        // i pixel panning (AC 13h) – jak w VGA, ale bez DAC/Mode X.
        var start = (_crtc[0x0C] << 8) | _crtc[0x0D];
        var pitch = _crtc[0x13] != 0 ? _crtc[0x13] * 2 : width >> 3;
        var compare = _crtc[0x18] | ((_crtc[7] & 0x10) << 4);
        var pan = _attributeController[0x13] & 0x07;
        var panInSplit = (_attributeController[0x10] & 0x20) == 0; // PPM: bit 5 rejestru trybu AC = 1 wyłącza panning w dolnym ekranie
        for (var y = 0; y < height; y++)
        {
            var split = y > compare;
            var row = split ? (y - compare - 1) * pitch : (start + y * pitch);
            var shift = split && !panInSplit ? 0 : pan;
            for (var x = 0; x < width; x++)
            {
                var source = x + shift;
                var offset = (row + (source >> 3)) & 0xFFFF;
                var mask = (byte)(0x80 >> (source & 7));
                var color = 0;
                for (var plane = 0; plane < 4; plane++)
                    if ((_planes[plane][offset] & mask) != 0) color |= 1 << plane;
                var value = (byte)(_attributeController[color] & 0x3F);
                indices[y * width + x] = cgaMonitor ? CgaMonitorColor(value) : value;
            }
        }
        return version;
    }

    /// <summary>
    /// W trybach 200-liniowych (15,7 kHz) monitor EGA działa jak CGA (RGBI): bity 0–2 rejestru palety to R, G, B, a bit 4 (wyjście „g/I”, pin 6)
    /// to intensywność dodająca 55h do wszystkich kanałów; bity 3 i 5 nie biorą udziału. Gry programujące paletę CGA (0–7, 10h–17h, np. Prince of Persia)
    /// dostają dzięki temu 16 kolorów CGA (biały zamiast jasnozielonego); brązowy (R+G bez intensywności) jak w monitorze CGA. Zwraca równoważny kolor 6-bitowy rgbRGB.
    /// </summary>
    internal static byte CgaMonitorColor(byte value)
    {
        if ((value & 0x10) != 0) return (byte)(0x38 | (value & 7));
        var color = value & 7;
        return (byte)(color == 6 ? 0x14 : color);
    }

    public virtual void Reset() => ResetRegisters();

    private void ResetRegisters()
    {
        Array.Clear(_sequencer);
        Array.Clear(_graphicsController);
        Array.Clear(_attributeController);
        Array.Clear(_crtc);
        _crtc[0x18] = 0xFF; // linia porównania po resecie = 1FFh (split screen wyłączony), jak ustawia go BIOS EGA
        _crtc[7] = 0x10;
        foreach (var plane in _planes) Array.Clear(plane);
        Array.Clear(_latches);
        Array.Fill(_textCells, (byte)' ');
        Array.Fill(_textAttributes, (ushort)0x07);
        _sequencer[0] = 0x03;
        _sequencer[2] = 0x0F;
        _sequencer[4] = 0x02;
        _graphicsController[6] = 0x0C; // text aperture B8000h, so PC BIOS text writes are visible before EGA setup
        _sequencerIndex = 0;
        _graphicsIndex = 0;
        _attributeIndex = 0;
        _crtcIndex = 0;
        _miscellaneousOutput = 0;
        _attributeDataPhase = false;
        _videoEnabled = true;
        _frameVersion++;
    }

    /// <summary>Podnosi wersję klatki (podklasy zmieniające stan wyświetlania).</summary>
    protected void MarkChanged() => _frameVersion++;

    /// <summary>Takty zegara bazowego PC (14,31818 MHz / 3); z nich liczona jest pozycja wiązki dla statusu 3DAh.</summary>
    public void Advance(long cycles) => _clock += cycles;

    protected virtual byte ReadStatus1()
    {
        _attributeDataPhase = false;
        // Rejestr 12h (koniec obrazu w pionie) zapisuje tylko oprogramowanie EGA; programy CGA piszą wartości 6845, więc dostają status CGA.
        if (_crtc[0x12] == 0) return _status1?.Invoke() ?? 0;

        // BIOS EGA w POST liczy linie obrazu między synchronizacjami pionowymi (200 albo 350) i mierzy czas ramki.
        var dotHz = (_miscellaneousOutput & 0x0C) == 0x04 ? 16_257_000.0 : 14_318_180.0;
        var characterDots = ((_sequencer[1] & 0x01) != 0 ? 8 : 9) * ((_sequencer[1] & 0x08) != 0 ? 2 : 1);
        var dots = (long)(_clock * (dotHz * 3 / 14_318_180.0));
        var lineDots = (_crtc[0] + 2) * characterDots;
        var line = dots / lineDots % (_crtc[6] + ((_crtc[7] & 0x01) << 8) + 1);
        var displayEnd = _crtc[0x12] + ((_crtc[7] & 0x02) << 7);
        var syncStart = _crtc[0x10] + ((_crtc[7] & 0x04) << 6);
        var syncLines = ((_crtc[0x11] - syncStart) & 0x0F) is var length and not 0 ? length : 16;
        var displayEnable = line <= displayEnd && dots % lineDots < (_crtc[1] + 1) * characterDots;
        // ponytail: bity diagnostyczne 4-5 (podgląd wyjść kolorów) są 1 w całym obszarze obrazu zamiast zależeć od koloru piksela;
        // POST EGA wymaga tylko, by pojawiały się w obrazie i znikały w wygaszaniu. Dekodować z palety, gdy coś zacznie ich używać.
        return (byte)((displayEnable ? 0x30 : 0x01) | (line >= syncStart && line < syncStart + syncLines ? 0x08 : 0));
    }

    private static byte ReadRegister(byte[] registers, byte index) => index < registers.Length ? registers[index] : (byte)0xFF;

    private static void WriteRegister(byte[] registers, byte index, byte value)
    {
        if (index < registers.Length) registers[index] = value;
    }

    protected bool TryMapAddress(uint address, out int offset)
    {
        offset = 0;
        var map = (_graphicsController[6] >> 2) & 3;
        var (start, size) = map switch
        {
            0 => (0xA0000u, 0x20000u),
            1 => (0xA0000u, 0x10000u),
            2 => (0xB0000u, 0x08000u),
            _ => (0xB8000u, 0x08000u)
        };
        if (address < start || address >= start + size) return false;
        offset = (int)((address - start) & (PlaneSize - 1));
        return true;
    }

    private static byte ApplyLogicalOperation(byte source, byte latch, int operation) => operation switch
    {
        1 => (byte)(source & latch),
        2 => (byte)(source | latch),
        3 => (byte)(source ^ latch),
        _ => source
    };
}
