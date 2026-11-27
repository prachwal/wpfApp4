using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.VicII;

public enum VicIIRegion { Pal, Ntsc }

/// <summary>Text-mode VIC-II with sprites and sprite collisions. Video callbacks address the chip's 14-bit window; framebuffer size follows the selected region.</summary>
public sealed class VicII : IMemoryMapped
{
    public const int CyclesPerLine = 63;
    public const int PalRasterLines = 312;
    public const int NtscCyclesPerLine = 65;
    public const int NtscRasterLines = 263;
    public const int PalFrameWidth = 384;
    public const int PalFrameHeight = 272;
    public const int NtscFrameWidth = 384;
    public const int NtscFrameHeight = 235;
    public const int BorderLeft = 32;
    private static readonly uint[] Palette = [0xFF000000,0xFFFFFFFF,0xFF813338,0xFF75CEC8,0xFF8E3C97,0xFF56AC4D,0xFF2E2C9B,0xFFEDF171,0xFF8E5029,0xFF553800,0xFFC46C71,0xFF4A4A4A,0xFF7B7B7B,0xFFA9FF9F,0xFF706DEB,0xFFB2B2B2];
    private readonly Func<ushort, byte> _readVideoMemory;
    private readonly Func<ushort, byte> _readColorRam;
    private readonly byte[] _registers = new byte[0x40];
    private readonly uint[] _frameBuffer;
    private readonly int _borderTop;
    private readonly int _cyclesPerLine;
    private readonly int _rasterLines;
    private int _cycle, _rasterLine;
    private byte _irqFlags, _irqMask;
    private bool _rasterCompareHigh;
    private byte _spriteSpriteCollisions, _spriteDataCollisions;

    public VicII(Func<ushort, byte> readVideoMemory, Func<ushort, byte> readColorRam, VicIIRegion region = VicIIRegion.Pal)
    {
        ArgumentNullException.ThrowIfNull(readVideoMemory); ArgumentNullException.ThrowIfNull(readColorRam);
        if (!Enum.IsDefined(region)) throw new ArgumentOutOfRangeException(nameof(region));
        _cyclesPerLine = region == VicIIRegion.Pal ? CyclesPerLine : NtscCyclesPerLine;
        _rasterLines = region == VicIIRegion.Pal ? PalRasterLines : NtscRasterLines;
        FrameWidth = region == VicIIRegion.Pal ? PalFrameWidth : NtscFrameWidth;
        FrameHeight = region == VicIIRegion.Pal ? PalFrameHeight : NtscFrameHeight;
        _borderTop = region == VicIIRegion.Pal ? 36 : 10;
        _frameBuffer = new uint[FrameWidth * FrameHeight];
        _readVideoMemory = readVideoMemory; _readColorRam = readColorRam;
        _registers[0x18] = 0x14;
        Array.Fill(_frameBuffer, Palette[0]);
    }

    public string Name => "VIC-II";
    public int FrameWidth { get; }
    public int FrameHeight { get; }
    public int RasterLine => _rasterLine;
    public int RasterCycle => _cycle;
    public bool Irq => (_irqFlags & _irqMask) != 0;
    public bool BaLow => IsBadLine(_rasterLine) && _cycle is >= 11 and < 54;
    public byte SpriteSpriteCollision => _spriteSpriteCollisions;
    public byte SpriteBackgroundCollision => _spriteDataCollisions;
    public ReadOnlySpan<uint> FrameBuffer => _frameBuffer;
    /// <summary>Liczba ukończonych klatek (do wykrywania zmian rastra).</summary>
    public long FrameCount { get; private set; }
    /// <summary>Ekran jest rysowany rastrem VIC: tryb bitmapowy (BMM) albo włączone sprite'y; zwykły tekst rysuje komórkowy renderer terminala.</summary>
    public bool RasterActive => ((_registers[0x11] & 0x20) != 0 && (_registers[0x11] & 0x10) != 0) || _registers[0x15] != 0;
    public int BorderTop => _borderTop;

    /// <summary>Kopiuje klatkę jako indeksy kolorów 0-15; wiersze ramki poza oknem 200 linii (górny i dolny pasek) dostają kolor ramki.</summary>
    public void CopyFrameIndices(Span<byte> indices)
    {
        if (indices.Length != _frameBuffer.Length) throw new ArgumentException("Bufor musi mieć rozmiar klatki VIC.", nameof(indices));
        var last = _frameBuffer[0];
        var index = (byte)Math.Max(Array.IndexOf(Palette, last), 0);
        for (var i = 0; i < _frameBuffer.Length; i++)
        {
            var pixel = _frameBuffer[i];
            if (pixel != last) { last = pixel; index = (byte)Math.Max(Array.IndexOf(Palette, pixel), 0); }
            indices[i] = index;
        }
        var border = (byte)(_registers[0x20] & 0x0F);
        indices[..(_borderTop * FrameWidth)].Fill(border);
        indices[((_borderTop + 200) * FrameWidth)..].Fill(border);
    }

    public byte Read(uint offset)
    {
        var register = (int)(offset & 0x3F);
        return register switch
        {
            0x11 => (byte)((_registers[0x11] & 0x7F) | ((_rasterLine & 0x100) != 0 ? 0x80 : 0)),
            0x12 => (byte)_rasterLine,
            0x16 => (byte)(_registers[register] | 0xC0),
            0x18 => (byte)(_registers[register] | 0x01),
            0x19 => (byte)(_irqFlags | 0x70 | (Irq ? 0x80 : 0)),
            0x1A => (byte)(_irqMask | 0xF0),
            0x1E => ReadAndClear(ref _spriteSpriteCollisions),
            0x1F => ReadAndClear(ref _spriteDataCollisions),
            >= 0x20 and <= 0x2E => (byte)(_registers[register] | 0xF0),
            >= 0x2F => 0xFF,
            _ => _registers[register]
        };
    }

    public void Write(uint offset, byte value)
    {
        var register = (int)(offset & 0x3F);
        switch (register)
        {
            case 0x1E or 0x1F or >= 0x2F: break;
            case 0x19: _irqFlags &= (byte)~(value & 0x0F); break;
            case 0x1A: _irqMask = (byte)(value & 0x0F); break;
            case 0x11: _registers[register] = (byte)(value & 0x7F); _rasterCompareHigh = (value & 0x80) != 0; break;
            case 0x12: _registers[register] = value; break;
            default: _registers[register] = (byte)(register >= 0x20 ? value & 0x0F : value); break;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        var frameCycles = (long)_cyclesPerLine * _rasterLines;
        if (cycles >= frameCycles)
        {
            for (var line = 0; line < _rasterLines; line++)
                RenderLine((_rasterLine + line) % _rasterLines);

            var compare = _registers[0x12] | (_rasterCompareHigh ? 0x100 : 0);
            if (compare < _rasterLines) _irqFlags |= 1;
            cycles %= frameCycles;
            FrameCount++;
        }

        while (cycles > 0)
        {
            var step = Math.Min(cycles, _cyclesPerLine - _cycle);
            _cycle += (int)step; cycles -= step;
            if (_cycle != _cyclesPerLine) continue;
            RenderLine(_rasterLine);
            _cycle = 0;
            _rasterLine++;
            if (_rasterLine == _rasterLines) { _rasterLine = 0; FrameCount++; }
            var compare = _registers[0x12] | (_rasterCompareHigh ? 0x100 : 0);
            if (_rasterLine == compare) _irqFlags |= 1;
        }
    }

    public void Reset()
    {
        Array.Clear(_registers); _registers[0x18] = 0x14;
        _cycle = _rasterLine = 0; _irqFlags = _irqMask = 0; _rasterCompareHigh = false;
        _spriteSpriteCollisions = _spriteDataCollisions = 0;
        Array.Fill(_frameBuffer, Palette[0]);
    }

    private bool IsBadLine(int raster) => (_registers[0x11] & 0x10) != 0 && raster is >= 0x30 and <= 0xF7
        && (raster & 7) == (_registers[0x11] & 7);

    private void RenderLine(int raster)
    {
        var y = raster - 0x33;
        var outputY = _borderTop + y;
        if ((uint)outputY >= (uint)FrameHeight) return;
        var border = Palette[_registers[0x20] & 0x0F];
        var row = _frameBuffer.AsSpan(outputY * FrameWidth, FrameWidth);
        row.Fill(border);
        if ((uint)y >= 200) return; // górna i dolna ramka (poza oknem 200 linii): sam kolor $D020 z chwili rysowania linii

        // Maska pierwszego planu grafiki: potrzebna do priorytetu sprite'ów (D01B) i kolizji sprite-tło (D01F).
        Span<bool> foreground = stackalloc bool[320];
        foreground.Clear();
        var screenBase = (ushort)(((_registers[0x18] >> 4) & 0x0F) * 0x400);
        if ((_registers[0x11] & 0x10) == 0)
        {
            RenderSprites(raster, screenBase, row.Slice(BorderLeft, 320), foreground);
            return;
        }
        var extendedColorMode = (_registers[0x11] & 0x40) != 0;
        if (extendedColorMode && ((_registers[0x11] & 0x20) != 0 || (_registers[0x16] & 0x10) != 0))
            row.Slice(BorderLeft, 320).Fill(Palette[0]); // ponytail: tryb nieprawidłowy traktowany jako samo tło (brak kolizji D01F)
        else if ((_registers[0x11] & 0x20) != 0)
            RenderBitmap(y, screenBase, (_registers[0x16] & 0x10) != 0, row, foreground);
        else
            RenderText(y, screenBase, extendedColorMode, row, foreground);
        RenderSprites(raster, screenBase, row.Slice(BorderLeft, 320), foreground);
    }

    // Tryb bitmapowy: hires (kolory z RAM ekranu: góra = pierwszy plan, dół = tło) albo multicolor (00 = $D021, 01/10 = nibble RAM ekranu, 11 = RAM kolorów).
    private void RenderBitmap(int y, ushort screenBase, bool multicolor, Span<uint> row, Span<bool> foreground)
    {
        var cellRow = y >> 3;
        var line = y & 7;
        var bitmapBase = ((_registers[0x18] >> 3) & 1) * 0x2000;
        for (var column = 0; column < 40; column++)
        {
            var cell = (cellRow * 40) + column;
            var screen = _readVideoMemory((ushort)((screenBase + cell) & 0x3FFF));
            var bits = _readVideoMemory((ushort)((bitmapBase + (cell * 8) + line) & 0x3FFF));
            var x = BorderLeft + (column * 8);
            if (!multicolor)
            {
                var ink = Palette[screen >> 4];
                var paper = Palette[screen & 0x0F];
                for (var bit = 0; bit < 8; bit++)
                {
                    var set = (bits & (0x80 >> bit)) != 0;
                    foreground[(column * 8) + bit] = set;
                    row[x + bit] = set ? ink : paper;
                }
                continue;
            }
            var colorRam = _readColorRam((ushort)cell) & 0x0F;
            for (var pair = 0; pair < 4; pair++)
            {
                var bitPair = (bits >> (6 - (pair * 2))) & 3;
                var colorIndex = bitPair switch { 0 => _registers[0x21] & 0x0F, 1 => screen >> 4, 2 => screen & 0x0F, _ => colorRam };
                foreground[(column * 8) + (pair * 2)] = foreground[(column * 8) + (pair * 2) + 1] = bitPair >= 2;
                row[x + (pair * 2)] = row[x + (pair * 2) + 1] = Palette[colorIndex];
            }
        }
    }

    private void RenderText(int y, ushort screenBase, bool extendedColorMode, Span<uint> row, Span<bool> foreground)
    {
        var cellRow = y >> 3;
        var glyphRow = y & 7;
        var characterBase = (ushort)(((_registers[0x18] >> 1) & 7) * 0x800);
        for (var column = 0; column < 40; column++)
        {
            var cell = cellRow * 40 + column;
            var character = _readVideoMemory((ushort)((screenBase + cell) & 0x3FFF));
            var background = _registers[0x21];
            if (extendedColorMode)
            {
                background = _registers[0x21 + (character >> 6)];
                character &= 0x3F;
            }
            var bits = _readVideoMemory((ushort)((characterBase + character * 8 + glyphRow) & 0x3FFF));
            var colorRam = (byte)(_readColorRam((ushort)cell) & 0x0F);
            var x = BorderLeft + column * 8;
            if (!extendedColorMode && (_registers[0x16] & 0x10) != 0 && (colorRam & 0x08) != 0)
            {
                for (var pair = 0; pair < 4; pair++)
                {
                    var bitPair = (bits >> (6 - pair * 2)) & 3;
                    // Pary "00" i "01" są tłem, "10" i "11" pierwszym planem.
                    foreground[column * 8 + pair * 2] = foreground[column * 8 + pair * 2 + 1] = bitPair >= 2;
                    var colorIndex = bitPair switch
                    {
                        0 => _registers[0x21],
                        1 => _registers[0x22],
                        2 => _registers[0x23],
                        _ => (byte)(colorRam & 0x07)
                    };
                    var color = Palette[colorIndex & 0x0F];
                    row[x + pair * 2] = color;
                    row[x + pair * 2 + 1] = color;
                }
            }
            else
            {
                var color = Palette[colorRam];
                for (var bit = 0; bit < 8; bit++)
                {
                    var set = (bits & (0x80 >> bit)) != 0;
                    foreground[column * 8 + bit] = set;
                    row[x + bit] = set ? color : Palette[background & 0x0F];
                }
            }
        }
    }

    // Sprite'y: rozwinięcie wiersza i priorytet przeniesione z C64VicIISpriteRenderer.PixelAt i C64VicIIPriorityMux
    // (projekt c64 autora). Rysowane i wykrywane tylko w oknie 320x200, bo ramka ma wyższy priorytet od sprite'ów.
    // ponytail: bez CSEL/RSEL/XSCROLL i bez zawijania X >= 0x1F8, jak reszta renderu tekstu.
    private void RenderSprites(int raster, ushort screenBase, Span<uint> window, ReadOnlySpan<bool> foreground)
    {
        var enabled = _registers[0x15];
        if (enabled == 0) return;
        Span<uint> data = stackalloc uint[8];
        byte active = 0;
        for (var sprite = 0; sprite < 8; sprite++)
        {
            var bit = 1 << sprite;
            if ((enabled & bit) == 0) continue;
            // Porównanie Y w cyklu 55 linii Y uruchamia DMA, więc pierwszy wiersz jest widoczny w linii Y+1.
            var line = raster - _registers[sprite * 2 + 1] - 1;
            if ((_registers[0x17] & bit) != 0) line >>= 1;
            if ((uint)line >= 21) continue;
            var pointer = _readVideoMemory((ushort)((screenBase + 0x3F8 + sprite) & 0x3FFF));
            var address = pointer * 64 + line * 3;
            data[sprite] = ((uint)_readVideoMemory((ushort)(address & 0x3FFF)) << 16)
                | ((uint)_readVideoMemory((ushort)((address + 1) & 0x3FFF)) << 8)
                | _readVideoMemory((ushort)((address + 2) & 0x3FFF));
            active |= (byte)bit;
        }
        if (active == 0) return;

        byte spriteSprite = 0, spriteData = 0;
        for (var x = 0; x < 320; x++)
        {
            byte opaque = 0;
            var winner = -1;
            byte winnerColor = 0;
            for (var sprite = 0; sprite < 8; sprite++)
            {
                if ((active & (1 << sprite)) == 0) continue;
                var x9 = _registers[sprite * 2] | ((_registers[0x10] >> sprite & 1) << 8);
                if (!SpritePixel(sprite, data[sprite], x + 24 - x9, out var color)) continue;
                opaque |= (byte)(1 << sprite);
                if (winner < 0) { winner = sprite; winnerColor = color; }
            }
            if (opaque == 0) continue;
            if ((opaque & (opaque - 1)) != 0) spriteSprite |= opaque;
            if (foreground[x]) spriteData |= opaque;
            // Sprite o najwyższym priorytecie (najniższy numer) przegrywa z pierwszym planem tylko z ustawionym MxDP.
            if (!(foreground[x] && (_registers[0x1B] & (1 << winner)) != 0))
                window[x] = Palette[winnerColor & 0x0F];
        }

        if (spriteSprite != 0)
        {
            var wasClear = _spriteSpriteCollisions == 0;
            _spriteSpriteCollisions |= spriteSprite;
            if (wasClear) _irqFlags |= 4;
        }
        if (spriteData != 0)
        {
            var wasClear = _spriteDataCollisions == 0;
            _spriteDataCollisions |= spriteData;
            if (wasClear) _irqFlags |= 2;
        }
    }

    private bool SpritePixel(int sprite, uint data, int dot, out byte color)
    {
        color = 0;
        var bit = 1 << sprite;
        var expanded = (_registers[0x1D] & bit) != 0;
        if ((uint)dot >= (expanded ? 48u : 24u)) return false;
        var shift = expanded ? dot >> 1 : dot;
        if ((_registers[0x1C] & bit) == 0)
        {
            color = _registers[0x27 + sprite];
            return (data & (1u << (23 - shift))) != 0;
        }
        var pair = (data >> (22 - 2 * (shift >> 1))) & 3;
        color = pair switch { 1 => _registers[0x25], 2 => _registers[0x27 + sprite], _ => _registers[0x26] };
        return pair != 0;
    }

    private static byte ReadAndClear(ref byte latch)
    {
        var value = latch;
        latch = 0;
        return value;
    }
}
