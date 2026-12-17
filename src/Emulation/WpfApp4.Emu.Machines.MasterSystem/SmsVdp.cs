namespace WpfApp4.Emu.Machines.MasterSystem;

public sealed record SmsVdpSnapshot(
    bool IsGameGear,
    byte[] Vram,
    byte[] Cram,
    byte[] Registers,
    byte Status,
    int Address,
    byte Code,
    byte CodeLatch,
    bool SecondByte,
    byte ReadBuffer,
    byte GgCramLatch,
    int LineCounter,
    bool LineIntPending,
    byte VScrollLatch);

/// <summary>
/// Sega Master System / Game Gear Mode 4 VDP:
/// 16 KiB VRAM, CRAM (32 bytes 6-bit RGB for SMS; 64 bytes 12-bit RGB for Game Gear),
/// 256x192 SMS raster / 160x144 Game Gear cropped viewport, BG tilemap with H/V scroll,
/// 64 sprites (8x8 or 8x16, zoom, 8-per-line limit, collision/overflow), and VBlank + line counter IRQs.
/// </summary>
public sealed class SmsVdp
{
    public const int SmsWidth = 256;
    public const int SmsHeight = 192;
    public const int SmsFrameSize = SmsWidth * SmsHeight;
    public const int GgWidth = 160;
    public const int GgHeight = 144;
    public const int GgFrameSize = GgWidth * GgHeight;
    public const int GgOffsetX = 48;
    public const int GgOffsetY = 24;
    public const int VramSize = 16 * 1024;
    public const int SmsCramSize = 32;
    public const int GgCramSize = 64;
    public const int RegisterCount = 11;

    private readonly byte[] _vram = new byte[VramSize];
    private readonly byte[] _cram;
    private readonly byte[] _registers = new byte[RegisterCount];
    private readonly uint[] _fullFrame = new uint[SmsFrameSize];
    private readonly int[] _bgPaletteIndices = new int[SmsWidth];
    private readonly bool[] _bgPriority = new bool[SmsWidth];
    private readonly bool[] _spriteDrawn = new bool[SmsWidth];
    private readonly int[] _lineSprites = new int[8];

    private byte _status;
    private int _address;
    private byte _code;
    private byte _codeLatch;
    private bool _secondByte;
    private byte _readBuffer;
    private byte _ggCramLatch;
    private int _lineCounter;
    private bool _lineIntPending;
    private byte _vScrollLatch;

    public SmsVdp(bool isGameGear = false)
    {
        IsGameGear = isGameGear;
        _cram = new byte[isGameGear ? GgCramSize : SmsCramSize];
        Reset();
    }

    public bool IsGameGear { get; }
    public int FrameWidth => IsGameGear ? GgWidth : SmsWidth;
    public int FrameHeight => IsGameGear ? GgHeight : SmsHeight;
    public int FrameSize => FrameWidth * FrameHeight;
    public ReadOnlySpan<byte> Registers => _registers;
    public ReadOnlySpan<byte> Vram => _vram;
    public ReadOnlySpan<byte> Cram => _cram;
    public byte Status => _status;
    public bool LineIntPending => _lineIntPending;

    public bool IntPending =>
        ((_status & 0x80) != 0 && (_registers[1] & 0x20) != 0)
        || (_lineIntPending && (_registers[0] & 0x10) != 0);

    public void Reset()
    {
        Array.Clear(_vram);
        Array.Clear(_cram);
        Array.Clear(_registers);
        _registers[10] = 0xFF;
        _status = 0;
        _address = 0;
        _code = 0;
        _codeLatch = 0;
        _secondByte = false;
        _readBuffer = 0;
        _ggCramLatch = 0;
        _lineCounter = 0;
        _lineIntPending = false;
        _vScrollLatch = 0;
        RenderFullFramePreserveStatus();
    }

    public byte Read(byte port)
    {
        if ((port & 1) == 0)
        {
            _secondByte = false;
            byte value = _readBuffer;
            _readBuffer = _vram[_address & 0x3FFF];
            _address = (_address + 1) & 0x3FFF;
            return value;
        }

        _secondByte = false;
        byte status = _status;
        _status &= 0x1F;
        _lineIntPending = false;
        return status;
    }

    public void Write(byte port, byte value)
    {
        if ((port & 1) == 0)
        {
            _secondByte = false;
            if (_code == 3)
            {
                WriteCram(value);
            }
            else
            {
                _vram[_address & 0x3FFF] = value;
            }

            _readBuffer = value;
            _address = (_address + 1) & 0x3FFF;
            return;
        }

        if (!_secondByte)
        {
            _codeLatch = value;
            _secondByte = true;
            return;
        }

        _secondByte = false;
        _code = (byte)((value >> 6) & 0x03);
        _address = (_codeLatch | ((value & 0x3F) << 8)) & 0x3FFF;

        switch (_code)
        {
            case 0:
                _readBuffer = _vram[_address];
                _address = (_address + 1) & 0x3FFF;
                break;
            case 2:
                int reg = value & 0x0F;
                if (reg < RegisterCount)
                {
                    _registers[reg] = _codeLatch;
                }
                break;
        }
    }

    public void StepLine(int line)
    {
        if (line == 0)
        {
            _vScrollLatch = _registers[9];
        }

        if (line is >= 0 and < SmsHeight)
        {
            RenderScanline(line);
        }

        if (line <= SmsHeight)
        {
            if (--_lineCounter < 0)
            {
                _lineCounter = _registers[10];
                _lineIntPending = true;
            }
        }
        else
        {
            _lineCounter = _registers[10];
        }

        if (line == SmsHeight)
        {
            _status |= 0x80;
        }
    }

    public void CopyVisibleFrame(Span<uint> destination)
    {
        if (destination.Length != FrameSize)
        {
            throw new ArgumentException($"VDP frame buffer must be {FrameWidth}x{FrameHeight} pixels.", nameof(destination));
        }

        if (!IsGameGear)
        {
            _fullFrame.CopyTo(destination);
            return;
        }

        for (int y = 0; y < GgHeight; y++)
        {
            _fullFrame.AsSpan((GgOffsetY + y) * SmsWidth + GgOffsetX, GgWidth)
                .CopyTo(destination.Slice(y * GgWidth, GgWidth));
        }
    }

    public void RenderFullFramePreserveStatus()
    {
        _vScrollLatch = _registers[9];
        for (int line = 0; line < SmsHeight; line++)
        {
            RenderScanline(line);
        }
    }

    public static byte ReadVCounter(int line) =>
        line <= 0xDA ? (byte)line : (byte)(line - 6);

    public static byte ReadHCounter(long frameCycle, int cyclesPerLine)
    {
        int cycleInLine = (int)(frameCycle % cyclesPerLine);
        return (byte)((cycleInLine * 256) / cyclesPerLine);
    }

    public SmsVdpSnapshot CaptureState() =>
        new(
            IsGameGear,
            (byte[])_vram.Clone(),
            (byte[])_cram.Clone(),
            (byte[])_registers.Clone(),
            _status,
            _address,
            _code,
            _codeLatch,
            _secondByte,
            _readBuffer,
            _ggCramLatch,
            _lineCounter,
            _lineIntPending,
            _vScrollLatch);

    public void RestoreState(SmsVdpSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.IsGameGear != IsGameGear)
        {
            throw new ArgumentException("VDP profile mismatch in snapshot.", nameof(snapshot));
        }

        if (snapshot.Vram is null || snapshot.Vram.Length != VramSize)
        {
            throw new ArgumentException($"SMS VDP snapshot must contain {VramSize} bytes of VRAM.", nameof(snapshot));
        }

        if (snapshot.Cram is null || snapshot.Cram.Length != _cram.Length)
        {
            throw new ArgumentException($"SMS VDP snapshot must contain {_cram.Length} bytes of CRAM.", nameof(snapshot));
        }

        if (snapshot.Registers is null || snapshot.Registers.Length != RegisterCount)
        {
            throw new ArgumentException($"SMS VDP snapshot must contain {RegisterCount} registers.", nameof(snapshot));
        }

        snapshot.Vram.CopyTo(_vram, 0);
        snapshot.Cram.CopyTo(_cram, 0);
        snapshot.Registers.CopyTo(_registers, 0);
        _status = snapshot.Status;
        _address = snapshot.Address & 0x3FFF;
        _code = (byte)(snapshot.Code & 0x03);
        _codeLatch = snapshot.CodeLatch;
        _secondByte = snapshot.SecondByte;
        _readBuffer = snapshot.ReadBuffer;
        _ggCramLatch = snapshot.GgCramLatch;
        _lineCounter = snapshot.LineCounter;
        _lineIntPending = snapshot.LineIntPending;
        _vScrollLatch = snapshot.VScrollLatch;
        RenderFullFramePreserveStatus();
    }

    private void WriteCram(byte value)
    {
        if (!IsGameGear)
        {
            _cram[_address & 0x1F] = value;
            return;
        }

        if ((_address & 1) == 0)
        {
            _ggCramLatch = value;
        }
        else
        {
            int evenAddress = _address & 0x3E;
            _cram[evenAddress] = _ggCramLatch;
            _cram[evenAddress | 1] = value;
        }
    }

    private void RenderScanline(int line)
    {
        int rowOffset = line * SmsWidth;
        int backdropIndex = 16 + (_registers[7] & 0x0F);

        if ((_registers[1] & 0x40) == 0)
        {
            uint backdrop = GetCramColor(backdropIndex);
            _fullFrame.AsSpan(rowOffset, SmsWidth).Fill(backdrop);
            return;
        }

        int nameTableBase = (_registers[2] & 0x0E) << 10;
        byte hScroll = (line < 16 && (_registers[0] & 0x40) != 0) ? (byte)0 : _registers[8];
        bool vScrollLock = (_registers[0] & 0x80) != 0;

        for (int x = 0; x < SmsWidth; x++)
        {
            int scrolledX = (x - hScroll) & 0xFF;
            int col = scrolledX >> 3;
            byte vScroll = (col >= 24 && vScrollLock) ? (byte)0 : _vScrollLatch;
            int scrolledY = (line + vScroll) % 224;
            int row = scrolledY >> 3;

            int entryAddr = (nameTableBase + (((row << 5) + col) << 1)) & 0x3FFF;
            int entry = _vram[entryAddr] | (_vram[(entryAddr + 1) & 0x3FFF] << 8);

            int tileIndex = entry & 0x01FF;
            bool hFlip = (entry & 0x0200) != 0;
            bool vFlip = (entry & 0x0400) != 0;
            int paletteOffset = (entry & 0x0800) != 0 ? 16 : 0;
            bool priority = (entry & 0x1000) != 0;

            int py = vFlip ? 7 - (scrolledY & 7) : (scrolledY & 7);
            int bit = hFlip ? (scrolledX & 7) : 7 - (scrolledX & 7);

            int patternAddr = ((tileIndex << 5) + (py << 2)) & 0x3FFF;
            int colorIdx = ((_vram[patternAddr] >> bit) & 1)
                | (((_vram[(patternAddr + 1) & 0x3FFF] >> bit) & 1) << 1)
                | (((_vram[(patternAddr + 2) & 0x3FFF] >> bit) & 1) << 2)
                | (((_vram[(patternAddr + 3) & 0x3FFF] >> bit) & 1) << 3);

            _bgPaletteIndices[x] = paletteOffset + colorIdx;
            _bgPriority[x] = priority && colorIdx != 0;
        }

        RenderSprites(line);

        if ((_registers[0] & 0x20) != 0)
        {
            for (int x = 0; x < 8; x++)
            {
                _bgPaletteIndices[x] = backdropIndex;
            }
        }

        for (int x = 0; x < SmsWidth; x++)
        {
            _fullFrame[rowOffset + x] = GetCramColor(_bgPaletteIndices[x]);
        }
    }

    private void RenderSprites(int line)
    {
        Array.Clear(_spriteDrawn);

        int satBase = (_registers[5] & 0x7E) << 7;
        int spritePatternBase = (_registers[6] & 0x04) << 11;
        int spriteHeight = (_registers[1] & 0x02) != 0 ? 16 : 8;
        bool spriteZoom = (_registers[1] & 0x01) != 0;
        int displayHeight = spriteZoom ? spriteHeight * 2 : spriteHeight;
        int displayWidth = spriteZoom ? 16 : 8;
        int shiftX = (_registers[0] & 0x08) != 0 ? -8 : 0;

        int foundCount = 0;
        for (int i = 0; i < 64; i++)
        {
            int rawY = _vram[(satBase + i) & 0x3FFF];
            if (rawY == 0xD0)
            {
                break;
            }

            int spriteTop = (rawY >= 0xE0 ? rawY - 256 : rawY) + 1;
            if (line < spriteTop || line >= spriteTop + displayHeight)
            {
                continue;
            }

            if (foundCount == 8)
            {
                _status |= 0x40;
                break;
            }

            _lineSprites[foundCount++] = i;
        }

        for (int s = 0; s < foundCount; s++)
        {
            int index = _lineSprites[s];
            int rawY = _vram[(satBase + index) & 0x3FFF];
            int spriteTop = (rawY >= 0xE0 ? rawY - 256 : rawY) + 1;
            int spriteX = _vram[(satBase + 128 + index * 2) & 0x3FFF] + shiftX;
            int tile = _vram[(satBase + 128 + index * 2 + 1) & 0x3FFF];
            if (spriteHeight == 16)
            {
                tile &= 0xFE;
            }

            int rowInSprite = line - spriteTop;
            if (spriteZoom)
            {
                rowInSprite >>= 1;
            }

            int patternAddr = (spritePatternBase + (tile << 5) + (rowInSprite << 2)) & 0x3FFF;
            byte b0 = _vram[patternAddr];
            byte b1 = _vram[(patternAddr + 1) & 0x3FFF];
            byte b2 = _vram[(patternAddr + 2) & 0x3FFF];
            byte b3 = _vram[(patternAddr + 3) & 0x3FFF];

            for (int dx = 0; dx < displayWidth; dx++)
            {
                int screenX = spriteX + dx;
                if ((uint)screenX >= SmsWidth)
                {
                    continue;
                }

                int bit = 7 - (spriteZoom ? (dx >> 1) : dx);
                int colorIdx = ((b0 >> bit) & 1)
                    | (((b1 >> bit) & 1) << 1)
                    | (((b2 >> bit) & 1) << 2)
                    | (((b3 >> bit) & 1) << 3);

                if (colorIdx == 0)
                {
                    continue;
                }

                if (_spriteDrawn[screenX])
                {
                    _status |= 0x20;
                    continue;
                }

                _spriteDrawn[screenX] = true;
                if (!_bgPriority[screenX])
                {
                    _bgPaletteIndices[screenX] = 16 + colorIdx;
                }
            }
        }
    }

    private uint GetCramColor(int index)
    {
        if (!IsGameGear)
        {
            byte c = _cram[index & 0x1F];
            uint r = (uint)((c & 0x03) * 85);
            uint g = (uint)(((c >> 2) & 0x03) * 85);
            uint b = (uint)(((c >> 4) & 0x03) * 85);
            return 0xFF000000u | (r << 16) | (g << 8) | b;
        }

        int cramAddr = (index & 0x1F) * 2;
        int entry = _cram[cramAddr] | (_cram[cramAddr + 1] << 8);
        uint ggR = (uint)((entry & 0x0F) * 17);
        uint ggG = (uint)(((entry >> 4) & 0x0F) * 17);
        uint ggB = (uint)(((entry >> 8) & 0x0F) * 17);
        return 0xFF000000u | (ggR << 16) | (ggG << 8) | ggB;
    }
}
