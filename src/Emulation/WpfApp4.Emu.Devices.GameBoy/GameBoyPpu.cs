using System.Buffers.Binary;

namespace WpfApp4.Emu.Devices.GameBoy;

/// <summary>DMG/CGB LCD controller and pixel processing unit.</summary>
/// <remarks>
/// Advances in PPU dots. This model renders DMG/CGB background, window and objects and exposes the LCD
/// access restrictions. Its transfer phase uses a fixed baseline plus SCX fine-scroll penalty; hardware
/// FIFO penalties (notably window/object fetch interactions) remain an accuracy limitation.
/// </remarks>
public sealed class GameBoyPpu
{
    public const int ScreenWidth = 160;
    public const int ScreenHeight = 144;
    public const int DotsPerLine = 456;
    public const int LinesPerFrame = 154;
    public const int FramebufferLength = ScreenWidth * ScreenHeight;

    private const byte LcdEnable = 0x80;
    private const byte BackgroundEnable = 0x01;
    private const byte ObjectsEnable = 0x02;
    private const byte WindowEnable = 0x20;
    private const int VramBankSize = 0x2000;
    private const int PaletteRamSize = 64;
    private const int SnapshotHeaderLength = 28;
    private const int SnapshotFramebufferLength = FramebufferLength * sizeof(int);
    private const int SnapshotSpriteLength = 5 * 10;
    private const int SnapshotLength = SnapshotHeaderLength + VramBankSize + 0xA0 + SnapshotFramebufferLength + SnapshotSpriteLength;
    private const int CgbSnapshotLength = SnapshotLength + VramBankSize + 4 + PaletteRamSize * 2;

    private readonly byte[] _vram;
    private readonly byte[] _oam = new byte[0xA0];
    private readonly byte[] _registers = new byte[0x0C];
    private readonly int[] _framebuffer = new int[FramebufferLength];
    private readonly Sprite[] _lineSprites = new Sprite[10];
    private readonly byte[] _bgPaletteRam = new byte[PaletteRamSize];
    private readonly byte[] _objPaletteRam = new byte[PaletteRamSize];
    private readonly int[] _bgPaletteArgb = new int[32];
    private readonly int[] _objPaletteArgb = new int[32];
    private int _lineSpriteCount;
    private int _dot;
    private int _line;
    private int _mode;
    private int _windowLine;
    private int _transferEndDot;
    private int _screenX;
    private int _vramBank;
    private byte _bcps;
    private byte _ocps;
    private bool _objPriorityDmg;
    private bool _windowUsedThisLine;
    private bool _statSignal;
    private bool _vblankInterrupt;
    private bool _statInterrupt;

    public GameBoyPpu(bool isCgb = false)
    {
        IsCgb = isCgb;
        _vram = new byte[isCgb ? VramBankSize * 2 : VramBankSize];
        Reset();
    }

    public bool IsCgb { get; }

    /// <summary>Current VRAM bank (0 or 1 in CGB mode, always 0 in DMG mode).</summary>
    public int VramBank => _vramBank;

    /// <summary>Current scanline (LY).</summary>
    public int Line => _line;

    /// <summary>Current dot position in the scanline, from 0 through 455.</summary>
    public int Dot => _dot;

    /// <summary>Current LCD mode: 0 HBlank, 1 VBlank, 2 OAM scan, 3 pixel transfer.</summary>
    public int Mode => _mode;

    /// <summary>DMG framebuffer in row-major 160x144 opaque ARGB pixels.</summary>
    public ReadOnlyMemory<int> Framebuffer => _framebuffer;

    public bool VBlankInterrupt => _vblankInterrupt;
    public bool StatInterrupt => _statInterrupt;

    public void ClearVBlankInterrupt() => _vblankInterrupt = false;
    public void ClearStatInterrupt() => _statInterrupt = false;

    /// <summary>Capture all state needed to resume rendering at the same dot.</summary>
    public byte[] CaptureState()
    {
        var state = new byte[IsCgb ? CgbSnapshotLength : SnapshotLength];
        state[0] = (byte)'G';
        state[1] = (byte)'B';
        state[2] = (byte)'P';
        state[3] = (byte)'P';
        state[4] = IsCgb ? (byte)2 : (byte)1;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(5), (ushort)_dot);
        state[7] = (byte)_line;
        state[8] = (byte)_mode;
        state[9] = (byte)_windowLine;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(10), (ushort)_transferEndDot);
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(12), (ushort)_screenX);
        state[14] = (byte)((_windowUsedThisLine ? 1 : 0)
                         | (_statSignal ? 2 : 0)
                         | (_vblankInterrupt ? 4 : 0)
                         | (_statInterrupt ? 8 : 0));
        state[15] = (byte)_lineSpriteCount;
        _registers.CopyTo(state, 16);
        _vram.AsSpan(0, VramBankSize).CopyTo(state.AsSpan(28));
        _oam.CopyTo(state, 28 + VramBankSize);

        var framebufferOffset = 28 + VramBankSize + _oam.Length;
        for (var i = 0; i < _framebuffer.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(framebufferOffset + i * sizeof(int)), _framebuffer[i]);

        var spriteOffset = framebufferOffset + SnapshotFramebufferLength;
        for (var i = 0; i < _lineSpriteCount; i++)
        {
            var sprite = _lineSprites[i];
            var offset = spriteOffset + i * 5;
            state[offset] = sprite.Y;
            state[offset + 1] = sprite.X;
            state[offset + 2] = sprite.Tile;
            state[offset + 3] = sprite.Flags;
            state[offset + 4] = (byte)sprite.Index;
        }

        if (IsCgb)
        {
            var cgbOffset = SnapshotLength;
            _vram.AsSpan(VramBankSize, VramBankSize).CopyTo(state.AsSpan(cgbOffset));
            cgbOffset += VramBankSize;
            state[cgbOffset++] = (byte)_vramBank;
            state[cgbOffset++] = _bcps;
            state[cgbOffset++] = _ocps;
            state[cgbOffset++] = _objPriorityDmg ? (byte)1 : (byte)0;
            _bgPaletteRam.CopyTo(state, cgbOffset);
            _objPaletteRam.CopyTo(state, cgbOffset + PaletteRamSize);
        }
        return state;
    }

    /// <summary>Restore a state previously produced by <see cref="CaptureState"/>.</summary>
    public void RestoreState(ReadOnlySpan<byte> state)
    {
        var expectedVersion = IsCgb ? (byte)2 : (byte)1;
        var expectedLength = IsCgb ? CgbSnapshotLength : SnapshotLength;
        if (state.Length != expectedLength
            || state[0] != (byte)'G' || state[1] != (byte)'B' || state[2] != (byte)'P' || state[3] != (byte)'P'
            || state[4] != expectedVersion || state[14] > 0x0F || state[15] > 10)
            throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));

        var dot = BinaryPrimitives.ReadUInt16LittleEndian(state[5..]);
        var line = state[7];
        var mode = state[8];
        var windowLine = state[9];
        var transferEndDot = BinaryPrimitives.ReadUInt16LittleEndian(state[10..]);
        var screenX = BinaryPrimitives.ReadUInt16LittleEndian(state[12..]);
        if (dot >= DotsPerLine || line >= LinesPerFrame || mode > 3 || windowLine > ScreenHeight
            || transferEndDot >= DotsPerLine || screenX > ScreenWidth)
            throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));

        var spriteOffset = 28 + VramBankSize + _oam.Length + SnapshotFramebufferLength;
        for (var i = 0; i < state[15]; i++)
        {
            var index = spriteOffset + i * 5 + 4;
            if (state[index] >= 40)
                throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));
        }

        if (IsCgb)
        {
            var metaOffset = SnapshotLength + VramBankSize;
            if (state[metaOffset] > 1 || (state[metaOffset + 1] & 0x40) != 0
                || (state[metaOffset + 2] & 0x40) != 0 || state[metaOffset + 3] > 1)
                throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));
        }

        state.Slice(16, _registers.Length).CopyTo(_registers);
        state.Slice(28, VramBankSize).CopyTo(_vram);
        state.Slice(28 + VramBankSize, _oam.Length).CopyTo(_oam);
        var framebufferOffset = 28 + VramBankSize + _oam.Length;
        for (var i = 0; i < _framebuffer.Length; i++)
            _framebuffer[i] = BinaryPrimitives.ReadInt32LittleEndian(state[(framebufferOffset + i * sizeof(int))..]);

        _dot = dot;
        _line = line;
        _mode = mode;
        _windowLine = windowLine;
        _transferEndDot = transferEndDot;
        _screenX = screenX;
        var flags = state[14];
        _windowUsedThisLine = (flags & 1) != 0;
        _statSignal = (flags & 2) != 0;
        _vblankInterrupt = (flags & 4) != 0;
        _statInterrupt = (flags & 8) != 0;
        _lineSpriteCount = state[15];
        for (var i = 0; i < _lineSpriteCount; i++)
        {
            var offset = spriteOffset + i * 5;
            _lineSprites[i] = new Sprite(state[offset], state[offset + 1], state[offset + 2], state[offset + 3], state[offset + 4]);
        }

        if (IsCgb)
        {
            var cgbOffset = SnapshotLength;
            state.Slice(cgbOffset, VramBankSize).CopyTo(_vram.AsSpan(VramBankSize, VramBankSize));
            cgbOffset += VramBankSize;
            _vramBank = state[cgbOffset++];
            _bcps = state[cgbOffset++];
            _ocps = state[cgbOffset++];
            _objPriorityDmg = state[cgbOffset++] != 0;
            state.Slice(cgbOffset, PaletteRamSize).CopyTo(_bgPaletteRam);
            state.Slice(cgbOffset + PaletteRamSize, PaletteRamSize).CopyTo(_objPaletteRam);
            RefreshAllPaletteColors();
        }
    }

    public void Reset()
    {
        Array.Clear(_vram);
        Array.Clear(_oam);
        Array.Clear(_registers);
        Array.Fill(_framebuffer, Shade(0));
        _dot = 0;
        _line = 0;
        _mode = 0;
        _windowLine = 0;
        _transferEndDot = 252;
        _screenX = 0;
        _vramBank = 0;
        _bcps = 0;
        _ocps = 0;
        _objPriorityDmg = !IsCgb;
        _lineSpriteCount = 0;
        _windowUsedThisLine = false;
        _statSignal = false;
        _vblankInterrupt = false;
        _statInterrupt = false;
        if (IsCgb)
        {
            Array.Fill(_bgPaletteRam, (byte)0xFF);
            Array.Fill(_objPaletteRam, (byte)0xFF);
            RefreshAllPaletteColors();
        }
        else
        {
            Array.Clear(_bgPaletteRam);
            Array.Clear(_objPaletteRam);
            Array.Clear(_bgPaletteArgb);
            Array.Clear(_objPaletteArgb);
        }
    }

    /// <summary>Advance the PPU by one dot.</summary>
    public void TickDot()
    {
        if ((_registers[0] & LcdEnable) == 0)
            return;

        if (_line < ScreenHeight)
        {
            if (_dot == 0)
            {
                _windowUsedThisLine = false;
                _screenX = 0;
                _lineSpriteCount = 0;
            }

            if (_line == 0 && _dot == 0)
                _windowLine = 0;

            if (_dot == 1)
                ScanSprites();

            if (_dot == 79)
            {
                _mode = 3;
                _transferEndDot = Math.Min(455, 252 + (_registers[3] & 7));
                UpdateStatSignal();
            }
            else if (_mode == 3 && _dot >= 92 && _dot < _transferEndDot)
            {
                RenderPixel();
                if (_dot == _transferEndDot - 1)
                {
                    _mode = 0;
                    UpdateStatSignal();
                }
            }
        }

        _dot++;
        if (_dot < DotsPerLine)
            return;

        _dot = 0;
        _line++;
        if (_line == ScreenHeight)
        {
            _mode = 1;
            _vblankInterrupt = true;
            UpdateStatSignal();
        }
        else if (_line >= LinesPerFrame)
        {
            _line = 0;
            _windowLine = 0;
            _mode = 2;
            UpdateStatSignal();
        }
        else if (_line < ScreenHeight)
        {
            _mode = 2;
            UpdateStatSignal();
        }
    }

    /// <summary>Read a PPU register by its low address byte (FF40-FF4B, plus CGB FF4F and FF68-FF6C).</summary>
    public byte ReadRegister(byte address) => address switch
    {
        0x40 => _registers[0],
        0x41 => (byte)(0x80 | (_registers[1] & 0x78) | (Coincidence ? 4 : 0) | _mode),
        0x42 => _registers[2],
        0x43 => _registers[3],
        0x44 => (byte)_line,
        0x45 => _registers[5],
        0x47 => _registers[7],
        0x48 => _registers[8],
        0x49 => _registers[9],
        0x4A => _registers[10],
        0x4B => _registers[11],
        0x4F when IsCgb => (byte)(0xFE | _vramBank),
        0x68 when IsCgb => (byte)(_bcps | 0x40),
        0x69 when IsCgb => LcdEnabled && _mode == 3 ? (byte)0xFF : _bgPaletteRam[_bcps & 0x3F],
        0x6A when IsCgb => (byte)(_ocps | 0x40),
        0x6B when IsCgb => LcdEnabled && _mode == 3 ? (byte)0xFF : _objPaletteRam[_ocps & 0x3F],
        0x6C when IsCgb => (byte)(0xFE | (_objPriorityDmg ? 1 : 0)),
        _ => 0xFF
    };

    /// <summary>Write a PPU register by its low address byte (FF40-FF4B, plus CGB FF4F and FF68-FF6C).</summary>
    public void WriteRegister(byte address, byte value)
    {
        if (address == 0x40)
        {
            var wasEnabled = (_registers[0] & LcdEnable) != 0;
            _registers[0] = value;
            var enabled = (value & LcdEnable) != 0;
            if (wasEnabled && !enabled)
            {
                _line = _dot = 0;
                _mode = 0;
                _windowLine = 0;
                _statSignal = false;
                Array.Fill(_framebuffer, Shade(0));
            }
            else if (!wasEnabled && enabled)
            {
                _line = _dot = 0;
                _mode = 2;
                _windowLine = 0;
                _statSignal = false;
                UpdateStatSignal();
            }
            return;
        }

        if (address == 0x41)
        {
            _registers[1] = (byte)((_registers[1] & 0x07) | (value & 0x78));
            UpdateStatSignal();
            return;
        }

        if (address == 0x44)
            return;
        if (address is 0x42 or 0x43 or 0x45 or 0x47 or 0x48 or 0x49 or 0x4A or 0x4B)
        {
            var index = address - 0x40;
            if (index < _registers.Length)
                _registers[index] = value;
            if (address == 0x45)
                UpdateStatSignal();
            return;
        }

        if (!IsCgb)
            return;

        switch (address)
        {
            case 0x4F:
                _vramBank = value & 1;
                break;
            case 0x68:
                _bcps = (byte)(value & 0xBF);
                break;
            case 0x69:
            {
                var index = _bcps & 0x3F;
                if (!(LcdEnabled && _mode == 3))
                {
                    _bgPaletteRam[index] = value;
                    UpdatePaletteColor(_bgPaletteRam, _bgPaletteArgb, index >> 1);
                }
                if ((_bcps & 0x80) != 0)
                    _bcps = (byte)(0x80 | ((index + 1) & 0x3F));
                break;
            }
            case 0x6A:
                _ocps = (byte)(value & 0xBF);
                break;
            case 0x6B:
            {
                var index = _ocps & 0x3F;
                if (!(LcdEnabled && _mode == 3))
                {
                    _objPaletteRam[index] = value;
                    UpdatePaletteColor(_objPaletteRam, _objPaletteArgb, index >> 1);
                }
                if ((_ocps & 0x80) != 0)
                    _ocps = (byte)(0x80 | ((index + 1) & 0x3F));
                break;
            }
            case 0x6C:
                _objPriorityDmg = (value & 1) != 0;
                break;
        }
    }

    public byte ReadVram(ushort address)
    {
        if (address is < 0x8000 or > 0x9FFF)
            throw new ArgumentOutOfRangeException(nameof(address));
        if (LcdEnabled && _mode == 3)
            return 0xFF;
        return _vram[(_vramBank << 13) | (address - 0x8000)];
    }

    public void WriteVram(ushort address, byte value)
    {
        if (address is < 0x8000 or > 0x9FFF)
            throw new ArgumentOutOfRangeException(nameof(address));
        if (LcdEnabled && _mode == 3)
            return;
        _vram[(_vramBank << 13) | (address - 0x8000)] = value;
    }

    /// <summary>DMA access to the currently selected VRAM bank, bypassing CPU-side Mode 3 locks.</summary>
    public void WriteVramDma(ushort address, byte value)
    {
        if (address is < 0x8000 or > 0x9FFF)
            throw new ArgumentOutOfRangeException(nameof(address));
        _vram[(_vramBank << 13) | (address - 0x8000)] = value;
    }

    public byte ReadOam(ushort address)
    {
        if (address is < 0xFE00 or > 0xFE9F)
            throw new ArgumentOutOfRangeException(nameof(address));
        if (LcdEnabled && _mode is 2 or 3)
            return 0xFF;
        return _oam[address - 0xFE00];
    }

    public void WriteOam(ushort address, byte value)
    {
        if (address is < 0xFE00 or > 0xFE9F)
            throw new ArgumentOutOfRangeException(nameof(address));
        if (LcdEnabled && _mode is 2 or 3)
            return;
        _oam[address - 0xFE00] = value;
    }

    /// <summary>DMA/debugger access that bypasses CPU-side OAM locks.</summary>
    public void WriteOamDma(int index, byte value)
    {
        if ((uint)index >= _oam.Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        _oam[index] = value;
    }

    private bool LcdEnabled => (_registers[0] & LcdEnable) != 0;
    private bool Coincidence => _line == _registers[5];

    private void UpdateStatSignal()
    {
        if (!LcdEnabled)
            return;
        var stat = _registers[1];
        var signal = ((_mode == 0 && (stat & 0x08) != 0)
                   || (_mode == 1 && (stat & 0x10) != 0)
                   || (_mode == 2 && (stat & 0x20) != 0)
                   || (Coincidence && (stat & 0x40) != 0));
        if (signal && !_statSignal)
            _statInterrupt = true;
        _statSignal = signal;
    }

    private void ScanSprites()
    {
        if ((_registers[0] & ObjectsEnable) == 0)
            return;
        var height = (_registers[0] & 0x04) != 0 ? 16 : 8;
        var top = _line + 16;
        for (var index = 0; index < 40 && _lineSpriteCount < 10; index++)
        {
            var offset = index * 4;
            var y = _oam[offset];
            var x = _oam[offset + 1];
            if (top < y || top >= y + height)
                continue;
            _lineSprites[_lineSpriteCount++] = new Sprite(y, x, _oam[offset + 2], _oam[offset + 3], index);
        }
    }

    private void RenderPixel()
    {
        var x = _screenX++;
        if (x >= ScreenWidth)
            return;

        if (IsCgb)
        {
            RenderCgbPixel(x);
            return;
        }

        var bgColor = GetBackgroundColor(x, out var fromWindow, out var bgRawColor);
        if (fromWindow)
            _windowUsedThisLine = true;
        var finalColor = bgColor;
        if ((_registers[0] & ObjectsEnable) != 0 && TryGetObjectColor(x, out var objectColor, out var behindBackground))
        {
            if (!behindBackground || bgRawColor == 0)
                finalColor = objectColor;
        }

        _framebuffer[_line * ScreenWidth + x] = Shade(finalColor);
        if (x == ScreenWidth - 1 && _windowUsedThisLine)
            _windowLine++;
    }

    private void RenderCgbPixel(int x)
    {
        var lcdc = _registers[0];
        var bgMasterPriority = (lcdc & BackgroundEnable) != 0;
        var pixelX = (x + _registers[3]) & 0xFF;
        var pixelY = (_line + _registers[2]) & 0xFF;
        var fromWindow = false;
        if ((lcdc & WindowEnable) != 0 && _line >= _registers[10] && x >= _registers[11] - 7)
        {
            pixelX = x - (_registers[11] - 7);
            pixelY = _windowLine;
            fromWindow = true;
            _windowUsedThisLine = true;
        }

        var mapBase = fromWindow
            ? ((lcdc & 0x40) != 0 ? 0x1C00 : 0x1800)
            : ((lcdc & 0x08) != 0 ? 0x1C00 : 0x1800);
        var tileX = (pixelX >> 3) & 31;
        var tileY = (pixelY >> 3) & 31;
        var mapOffset = mapBase + tileY * 32 + tileX;
        var tile = _vram[mapOffset];
        var attr = _vram[VramBankSize + mapOffset];
        var bgPalette = attr & 0x07;
        var vramBankOffset = (attr & 0x08) != 0 ? VramBankSize : 0;
        var row = pixelY & 7;
        if ((attr & 0x40) != 0)
            row = 7 - row;
        var col = pixelX & 7;
        if ((attr & 0x20) != 0)
            col = 7 - col;

        var tileAddress = ((lcdc & 0x10) != 0 ? tile * 16 : 0x1000 + (sbyte)tile * 16) + vramBankOffset;
        var bit = 7 - col;
        var low = _vram[tileAddress + row * 2];
        var high = _vram[tileAddress + row * 2 + 1];
        var bgRawColor = ((low >> bit) & 1) | (((high >> bit) & 1) << 1);
        var bgPriority = (attr & 0x80) != 0;
        var finalArgb = _bgPaletteArgb[bgPalette * 4 + bgRawColor];

        if ((lcdc & ObjectsEnable) != 0 && TryGetCgbObjectColor(x, out var objectArgb, out var objBehindBg))
        {
            if (!bgMasterPriority || bgRawColor == 0 || (!bgPriority && !objBehindBg))
                finalArgb = objectArgb;
        }

        _framebuffer[_line * ScreenWidth + x] = finalArgb;
        if (x == ScreenWidth - 1 && _windowUsedThisLine)
            _windowLine++;
    }

    private bool TryGetCgbObjectColor(int x, out int argb, out bool behindBackground)
    {
        var bestX = int.MaxValue;
        var bestIndex = int.MaxValue;
        var bestArgb = 0;
        var bestFlags = 0;
        var height = (_registers[0] & 0x04) != 0 ? 16 : 8;
        foreach (var sprite in _lineSprites.AsSpan(0, _lineSpriteCount))
        {
            var left = sprite.X - 8;
            var column = x - left;
            if ((uint)column >= 8 || sprite.X == 0 || sprite.X >= 168)
                continue;

            var row = _line + 16 - sprite.Y;
            if ((sprite.Flags & 0x40) != 0)
                row = height - 1 - row;
            if ((sprite.Flags & 0x20) != 0)
                column = 7 - column;
            var tile = sprite.Tile;
            if (height == 16)
            {
                tile &= 0xFE;
                if (row >= 8)
                {
                    tile++;
                    row -= 8;
                }
            }

            var vramBankOffset = (sprite.Flags & 0x08) != 0 ? VramBankSize : 0;
            var tileOffset = vramBankOffset + tile * 16 + row * 2;
            var bit = 7 - column;
            var raw = ((_vram[tileOffset] >> bit) & 1) | (((_vram[tileOffset + 1] >> bit) & 1) << 1);
            if (raw == 0)
                continue;

            if (_objPriorityDmg)
            {
                if (sprite.X > bestX || (sprite.X == bestX && sprite.Index > bestIndex))
                    continue;
            }
            else if (sprite.Index > bestIndex)
            {
                continue;
            }

            bestX = sprite.X;
            bestIndex = sprite.Index;
            bestArgb = _objPaletteArgb[(sprite.Flags & 0x07) * 4 + raw];
            bestFlags = sprite.Flags;
            if (!_objPriorityDmg)
                break;
        }

        argb = bestArgb;
        behindBackground = (bestFlags & 0x80) != 0;
        return bestIndex != int.MaxValue;
    }

    private void RefreshAllPaletteColors()
    {
        for (var i = 0; i < 32; i++)
        {
            UpdatePaletteColor(_bgPaletteRam, _bgPaletteArgb, i);
            UpdatePaletteColor(_objPaletteRam, _objPaletteArgb, i);
        }
    }

    private static void UpdatePaletteColor(byte[] ram, int[] argbTable, int colorIndex)
    {
        var lo = ram[colorIndex * 2];
        var hi = ram[colorIndex * 2 + 1];
        var rgb555 = lo | (hi << 8);
        var r5 = rgb555 & 0x1F;
        var g5 = (rgb555 >> 5) & 0x1F;
        var b5 = (rgb555 >> 10) & 0x1F;
        var r8 = (r5 << 3) | (r5 >> 2);
        var g8 = (g5 << 3) | (g5 >> 2);
        var b8 = (b5 << 3) | (b5 >> 2);
        argbTable[colorIndex] = unchecked((int)(0xFF000000u | ((uint)r8 << 16) | ((uint)g8 << 8) | (uint)b8));
    }

    private int GetBackgroundColor(int x, out bool fromWindow, out int rawColor)
    {
        var lcdc = _registers[0];
        fromWindow = false;
        if ((lcdc & BackgroundEnable) == 0)
        {
            rawColor = 0;
            return 0;
        }

        var pixelX = (x + _registers[3]) & 0xFF;
        var pixelY = (_line + _registers[2]) & 0xFF;
        if ((lcdc & WindowEnable) != 0 && _line >= _registers[10] && x >= _registers[11] - 7)
        {
            pixelX = x - (_registers[11] - 7);
            pixelY = _windowLine;
            fromWindow = true;
        }

        var mapBase = fromWindow
            ? ((lcdc & 0x40) != 0 ? 0x1C00 : 0x1800)
            : ((lcdc & 0x08) != 0 ? 0x1C00 : 0x1800);
        var tileX = (pixelX >> 3) & 31;
        var tileY = (pixelY >> 3) & 31;
        var tile = _vram[mapBase + tileY * 32 + tileX];
        var tileAddress = (lcdc & 0x10) != 0
            ? tile * 16
            : 0x1000 + (sbyte)tile * 16;
        var row = pixelY & 7;
        var bit = 7 - (pixelX & 7);
        var low = _vram[tileAddress + row * 2];
        var high = _vram[tileAddress + row * 2 + 1];
        rawColor = ((low >> bit) & 1) | (((high >> bit) & 1) << 1);
        return (_registers[7] >> (rawColor * 2)) & 3;
    }

    private bool TryGetObjectColor(int x, out int color, out bool behindBackground)
    {
        // DMG priority is smaller X first, then lower OAM index.
        var bestX = int.MaxValue;
        var bestIndex = int.MaxValue;
        var bestColor = 0;
        var bestFlags = 0;
        var height = (_registers[0] & 0x04) != 0 ? 16 : 8;
        foreach (var sprite in _lineSprites.AsSpan(0, _lineSpriteCount))
        {
            var left = sprite.X - 8;
            var column = x - left;
            if ((uint)column >= 8 || sprite.X == 0 || sprite.X >= 168)
                continue;

            var row = _line + 16 - sprite.Y;
            if ((sprite.Flags & 0x40) != 0)
                row = height - 1 - row;
            if ((sprite.Flags & 0x20) != 0)
                column = 7 - column;
            var tile = sprite.Tile;
            if (height == 16)
            {
                tile &= 0xFE;
                if (row >= 8)
                {
                    tile++;
                    row -= 8;
                }
            }

            var tileOffset = tile * 16 + row * 2;
            var bit = 7 - column;
            var raw = ((_vram[tileOffset] >> bit) & 1) | (((_vram[tileOffset + 1] >> bit) & 1) << 1);
            if (raw == 0)
                continue;
            if (sprite.X > bestX || (sprite.X == bestX && sprite.Index > bestIndex))
                continue;
            bestX = sprite.X;
            bestIndex = sprite.Index;
            bestColor = (_registers[(sprite.Flags & 0x10) != 0 ? 9 : 8] >> (raw * 2)) & 3;
            bestFlags = sprite.Flags;
        }

        color = bestColor;
        behindBackground = (bestFlags & 0x80) != 0;
        return bestX != int.MaxValue;
    }

    private static int Shade(int color) => color switch
    {
        0 => unchecked((int)0xFFFFFFFF),
        1 => unchecked((int)0xFFAAAAAA),
        2 => unchecked((int)0xFF555555),
        _ => unchecked((int)0xFF000000)
    };

    private readonly record struct Sprite(byte Y, byte X, byte Tile, byte Flags, int Index);
}
