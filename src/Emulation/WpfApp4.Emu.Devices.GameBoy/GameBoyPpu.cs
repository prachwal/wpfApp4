using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.GameBoy;

/// <summary>DMG/CGB LCD controller and pixel processing unit.</summary>
/// <remarks>
/// Advances in PPU dots. The background fetcher reads the tile number, low byte and high byte
/// on separate dots. Window and object stalls follow Pan Docs Rendering and pixel_fifo.
/// </remarks>
// perf-reviewed 2026-12-18: Release 30 CGB frames / 10 objects, best of 5: 19.35 -> 18.80 ms, 0 B; window disabled.
// Release 30 frames / 10 objects after STAT synchronization: CGB 20.69 -> 18.42 ms, DMG 27.58 -> 27.02 ms, 0 B.
// After SCX sampling: CGB 18.42 -> 19.44 ms, DMG 27.02 -> 27.65 ms, 0 B, best of 5.
// After line 0 STAT timing: CGB 18.46 -> 18.68 ms, DMG 27.00 -> 27.08 ms, 0 B, best of 5.
// After WX=0 timing: CGB 18.68 -> 18.29 ms, DMG 27.08 -> 27.10 ms, 0 B, best of 5.
// After WX fetch cancellation: CGB 18.29 -> 17.61 ms, DMG 27.10 -> 26.58 ms, 0 B, best of 5.
// After clipped object fetch: CGB 19.44 -> 18.46 ms, DMG 27.65 -> 27.00 ms, 0 B, best of 5.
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
    private const int TransferSnapshotLength = 16;
    private const int FetchSnapshotLength = 38;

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
    private int _startupDots;
    private int _stallDots;
    private int _nextSprite;
    private int _lastObjTile;
    private bool _lastObjWindow;
    private bool _windowStarted;
    private int _windowStartX;
    private int _lcdOffset;
    private int _fineScroll;
    private int _fetchTileX;
    private int _tilePixelsRemaining;
    private int _tilePixelOffset;
    private byte _tileLow, _tileHigh, _tileAttributes;
    private int _fetchPhase, _fetchDelay, _fetchPixelOffset, _fetchAddress;
    private byte _fetchLow, _fetchHigh, _fetchAttributes, _fetchTile, _fetchRow;
    private bool _windowFetch, _discardFetch;
    private bool _suppressWindowInsertion;
    private bool _wxJustChanged;
    private int _windowDiscard;
    private byte _visibleScy, _scyDelay;
    private byte _previousMapBits, _mapDelay;
    private byte _previousScx, _scxDelay;
    private bool _tileSelectGlitch;
    private bool _tileSelectPending;
    private bool _tileSelectSkipHigh;
    private byte _tileSelectData;
    private readonly byte[] _objectLow = new byte[10], _objectHigh = new byte[10];
    private int _objectFetchIndex, _objectFetchPhase, _objectFetchDelay, _objectFetchAddress;
    private ushort _objectFetched;
    private int _vramBank;
    private byte _bcps;
    private byte _ocps;
    private bool _objPriorityDmg;
    private bool _opri;
    private bool _windowUsedThisLine;
    private bool _windowYMatched;
    private bool _statSignal;
    private byte _statWriteDelay;
    private bool _vblankInterrupt;
    private bool _statInterrupt;

    public GameBoyPpu(bool isCgb = false, bool dmgCompatibility = false, bool cgbRevisionC = false)
    {
        if (dmgCompatibility && !isCgb) throw new ArgumentException("DMG compatibility requires CGB hardware.", nameof(dmgCompatibility));
        if (cgbRevisionC && !isCgb) throw new ArgumentException("CGB revision C requires CGB hardware.", nameof(cgbRevisionC));
        IsCgb = isCgb;
        DmgCompatibility = dmgCompatibility;
        CgbRevisionC = cgbRevisionC;
        ColorMode = isCgb && !dmgCompatibility;
        _vram = new byte[isCgb ? VramBankSize * 2 : VramBankSize];
        Reset();
    }

    public bool IsCgb { get; }
    public bool DmgCompatibility { get; }
    public bool CgbRevisionC { get; }
    private bool ColorMode { get; }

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
        var state = new byte[(IsCgb ? CgbSnapshotLength + 3 : SnapshotLength) + TransferSnapshotLength + FetchSnapshotLength];
        state[0] = (byte)'G';
        state[1] = (byte)'B';
        state[2] = (byte)'P';
        state[3] = (byte)'P';
        state[4] = IsCgb ? (byte)13 : (byte)8;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(5), (ushort)_dot);
        state[7] = (byte)_line;
        state[8] = (byte)_mode;
        state[9] = (byte)_windowLine;
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(10), (ushort)_transferEndDot);
        BinaryPrimitives.WriteUInt16LittleEndian(state.AsSpan(12), (ushort)_screenX);
        state[14] = (byte)((_windowUsedThisLine ? 1 : 0)
                         | (_statSignal ? 2 : 0)
                         | (_vblankInterrupt ? 4 : 0)
                         | (_statInterrupt ? 8 : 0)
                         | (_windowYMatched ? 16 : 0)
                         | (_discardFetch ? 32 : 0)
                         | (DmgCompatibility ? 64 : 0)
                         | (CgbRevisionC ? 128 : 0));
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
            // The upper bits retain the delayed CGB map selection across a save.
            state[cgbOffset++] = (byte)((_objPriorityDmg ? 1 : 0) | ((_previousMapBits & 8) >> 2)
                | ((_previousMapBits & 0x40) >> 4) | (_mapDelay << 3) | (_opri ? 32 : 0));
            _bgPaletteRam.CopyTo(state, cgbOffset);
            _objPaletteRam.CopyTo(state, cgbOffset + PaletteRamSize);
        }
        int transferOffset = IsCgb ? CgbSnapshotLength : SnapshotLength;
        var transfer = state.AsSpan(transferOffset, TransferSnapshotLength);
        transfer[0] = (byte)_startupDots;
        transfer[1] = (byte)_stallDots;
        transfer[2] = (byte)_nextSprite;
        BinaryPrimitives.WriteInt16LittleEndian(transfer[3..], (short)_lastObjTile);
        transfer[5] = _lastObjWindow ? (byte)1 : (byte)0;
        transfer[6] = _windowStarted ? (byte)1 : (byte)0;
        if (IsCgb) BinaryPrimitives.WriteInt16LittleEndian(transfer[7..], (short)_windowStartX);
        else
        {
            transfer[7] = (byte)(_windowStartX + 7);
            transfer[8] = (byte)_lcdOffset;
        }
        transfer[9] = (byte)_fineScroll;
        transfer[10] = (byte)_fetchTileX;
        transfer[11] = (byte)_tilePixelsRemaining;
        transfer[12] = (byte)_tilePixelOffset;
        transfer[13] = _tileLow;
        transfer[14] = _tileHigh;
        transfer[15] = _tileAttributes;
        var fetch = state.AsSpan(transferOffset + TransferSnapshotLength, FetchSnapshotLength);
        fetch[0] = (byte)_fetchPhase;
        fetch[1] = (byte)_fetchDelay;
        fetch[2] = (byte)_fetchPixelOffset;
        BinaryPrimitives.WriteUInt16LittleEndian(fetch[3..], (ushort)_fetchAddress);
        fetch[5] = _fetchLow;
        fetch[6] = _fetchHigh;
        fetch[7] = _fetchAttributes;
        // CGB v12 stores the SCX delay in the spare upper fetch flags.
        fetch[8] = (byte)((_windowFetch ? 1 : 0) | (_statWriteDelay << 1) | (_tileSelectGlitch ? 16 : 0)
            | (_scxDelay << 5) | (_suppressWindowInsertion ? 32 : 0)
            | (_wxJustChanged ? 64 : 0) | (_tileSelectPending ? 128 : 0));
        fetch[9] = (byte)(_objectFetchIndex + 1);
        fetch[10] = (byte)_objectFetchPhase;
        fetch[11] = (byte)_objectFetchDelay;
        BinaryPrimitives.WriteUInt16LittleEndian(fetch[12..], (ushort)_objectFetchAddress);
        BinaryPrimitives.WriteUInt16LittleEndian(fetch[14..], _objectFetched);
        _objectLow.CopyTo(fetch[16..]);
        _objectHigh.CopyTo(fetch[26..]);
        fetch[36] = _fetchTile;
        fetch[37] = (byte)(_fetchRow | (_windowDiscard << 3) | (_tileSelectSkipHigh ? 128 : 0));
        // The upper bits of the SCY delay byte retain the previous SCX high bits.
        if (IsCgb) { state[^3] = _visibleScy; state[^2] = (byte)(_scyDelay | _previousScx); state[^1] = _tileSelectData; }
        return state;
    }

    /// <summary>Restore a state previously produced by <see cref="CaptureState"/>.</summary>
    public void RestoreState(ReadOnlySpan<byte> state)
    {
        var legacyVersion = IsCgb ? (byte)2 : (byte)1;
        var transferVersion = IsCgb ? (byte)4 : (byte)3;
        var currentVersion = IsCgb ? (byte)13 : (byte)8;
        var legacyLength = IsCgb ? CgbSnapshotLength : SnapshotLength;
        var legacy = state.Length == legacyLength && state[4] == legacyVersion;
        var oldTransfer = state.Length == legacyLength + TransferSnapshotLength && state[4] == transferVersion;
        var previousFetch = IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength && state[4] == 6;
        var previousAddressTiming = state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + (IsCgb ? 2 : 0)
            && state[4] == (IsCgb ? 7 : 5);
        var previousStatTiming = !IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength && state[4] == 6;
        var previousLcdTiming = !IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength && state[4] == 7;
        var previousTileSelect = IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + 2 && state[4] == 8;
        var previousTileData = IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + 2 && state[4] == 9;
        var previousMapTiming = IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + 3 && state[4] == 10;
        var previousScxTiming = IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + 3 && state[4] == 11;
        var previousOpri = IsCgb && state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + 3 && state[4] == 12;
        var current = (state.Length == legacyLength + TransferSnapshotLength + FetchSnapshotLength + (IsCgb ? 3 : 0)
            && state[4] == currentVersion) || previousFetch || previousAddressTiming || previousStatTiming || previousLcdTiming || previousTileSelect || previousTileData || previousMapTiming || previousScxTiming || previousOpri;
        if ((!legacy && !oldTransfer && !current)
            || state[0] != (byte)'G' || state[1] != (byte)'B' || state[2] != (byte)'P' || state[3] != (byte)'P'
            || (!current && state[14] > 0x0F) || state[15] > 10
            || ((state[14] & 0x40) != 0) != DmgCompatibility
            || ((state[14] & 0x80) != 0) != CgbRevisionC)
            throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));

        if (!legacy)
        {
            var transfer = state.Slice(legacyLength, TransferSnapshotLength);
            if (transfer[0] > 19 || transfer[1] > 11 || transfer[2] > state[15]
                || transfer[5] > 1 || transfer[6] > 1 || transfer[9] > 7 || transfer[10] > 32
                || transfer[11] > 8 || transfer[12] > 7
                || (!IsCgb && state[4] == 8 && (transfer[7] > 166 || transfer[8] > 160)))
                throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));
        }
        if (current)
        {
            var fetch = state[(legacyLength + TransferSnapshotLength)..];
            int address = BinaryPrimitives.ReadUInt16LittleEndian(fetch[3..]);
            int objectAddress = BinaryPrimitives.ReadUInt16LittleEndian(fetch[12..]);
            int fetchFlags = IsCgb && state[4] >= 12 ? fetch[8] & 31 : !IsCgb ? fetch[8] & ~96 : fetch[8];
            bool mapAddress = !previousFetch && !previousAddressTiming && fetch[0] is 1 or 2;
            if (fetch[0] > 6 || fetch[1] > 6 || fetch[2] > 7 || ((fetchFlags & ~16) >> 1) > 4
                || (IsCgb && state[4] >= 12 && ((fetch[8] >> 5) & 3) > 2)
                || ((!IsCgb || previousTileSelect) && (fetch[8] & 16) != 0)
                || ((IsCgb || previousStatTiming || previousAddressTiming || previousFetch) && fetchFlags > (previousTileSelect || previousAddressTiming || previousFetch ? 1 : 17)) || ((fetch[37] & 127) >> 3) > 14
                || (mapAddress ? address >= VramBankSize : address >= _vram.Length - 1 || (address & 1) != 0)
                || fetch[9] > state[15] || fetch[10] > 6 || fetch[11] > 5
                || objectAddress >= _vram.Length - 1 || (objectAddress & 1) != 0
                || BinaryPrimitives.ReadUInt16LittleEndian(fetch[14..]) >= 1024)
                throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));
        }
        if (IsCgb && !previousFetch && current && (previousTileData ? state[^1] : state[^2] & (state[4] >= 12 ? 3 : 255)) > 2)
            throw new ArgumentException("Invalid Game Boy SCY delay.", nameof(state));

        var dot = BinaryPrimitives.ReadUInt16LittleEndian(state[5..]);
        var line = state[7];
        var mode = state[8];
        var windowLine = state[9];
        var transferEndDot = BinaryPrimitives.ReadUInt16LittleEndian(state[10..]);
        var screenX = BinaryPrimitives.ReadUInt16LittleEndian(state[12..]);
        if (dot >= DotsPerLine || line >= LinesPerFrame || mode > 3
            || transferEndDot >= DotsPerLine || screenX > ScreenWidth
            || (!IsCgb && state[4] == 8 && state[legacyLength + 8] > screenX))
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
            int mapState = state[metaOffset + 3] & (state[4] >= 13 ? 0xDF : 0xFF);
            if (state[metaOffset] > 1 || (state[metaOffset + 1] & 0x40) != 0
                || (state[metaOffset + 2] & 0x40) != 0
                || (mapState > 1 && (state[4] is not (11 or 12 or 13) || (mapState >> 3) > 2)))
                throw new ArgumentException("Invalid Game Boy PPU state.", nameof(state));
        }

        state.Slice(16, _registers.Length).CopyTo(_registers);
        _visibleScy = IsCgb && current && !previousFetch ? (previousTileData || previousTileSelect || previousAddressTiming ? state[^2] : state[^3]) : _registers[2];
        _scyDelay = IsCgb && current && !previousFetch ? (previousTileData || previousTileSelect || previousAddressTiming ? state[^1] : (byte)(state[^2] & 3)) : (byte)0;
        _previousScx = IsCgb && state[4] >= 12 ? (byte)(state[^2] & 0xF8) : (byte)0;
        _scxDelay = IsCgb && state[4] >= 12 ? (byte)((state[legacyLength + TransferSnapshotLength + 8] >> 5) & 3) : (byte)0;
        _tileSelectData = IsCgb && current && !previousFetch && !previousTileSelect && !previousTileData && !previousAddressTiming ? state[^1] : (byte)0;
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
        _statWriteDelay = 0;
        _tileSelectGlitch = false;
        _wxJustChanged = false;
        _vblankInterrupt = (flags & 4) != 0;
        _statInterrupt = (flags & 8) != 0;
        _windowYMatched = current ? (flags & 16) != 0 : line >= _registers[10];
        _discardFetch = current && (flags & 32) != 0;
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
            byte mapState = state[cgbOffset++];
            _objPriorityDmg = (mapState & 1) != 0;
            _opri = state[4] >= 13 ? (mapState & 32) != 0 : _objPriorityDmg;
            _previousMapBits = (byte)(((mapState & 2) << 2) | ((mapState & 4) << 4));
            _mapDelay = (byte)((mapState >> 3) & 3);
            state.Slice(cgbOffset, PaletteRamSize).CopyTo(_bgPaletteRam);
            state.Slice(cgbOffset + PaletteRamSize, PaletteRamSize).CopyTo(_objPaletteRam);
            RefreshAllPaletteColors();
        }

        if (!legacy)
        {
            var transfer = state.Slice(legacyLength, TransferSnapshotLength);
            _startupDots = transfer[0];
            _stallDots = transfer[1];
            _nextSprite = transfer[2];
            _lastObjTile = BinaryPrimitives.ReadInt16LittleEndian(transfer[3..]);
            _lastObjWindow = transfer[5] != 0;
            _windowStarted = transfer[6] != 0;
            _windowStartX = !IsCgb && state[4] == 8 ? transfer[7] - 7 : BinaryPrimitives.ReadInt16LittleEndian(transfer[7..]);
            _lcdOffset = !IsCgb && state[4] == 8 ? transfer[8] : 0;
            _fineScroll = transfer[9];
            _fetchTileX = transfer[10];
            _tilePixelsRemaining = transfer[11];
            _tilePixelOffset = transfer[12];
            _tileLow = transfer[13];
            _tileHigh = transfer[14];
            _tileAttributes = transfer[15];
        }
        else
        {
            ResetTransfer();
            // Older states store the selected objects in OAM order.
            for (var i = 1; i < _lineSpriteCount; i++)
            {
                var sprite = _lineSprites[i];
                var position = i;
                while (position > 0 && _lineSprites[position - 1].X > sprite.X)
                {
                    _lineSprites[position] = _lineSprites[position - 1];
                    position--;
                }
                _lineSprites[position] = sprite;
            }
            _fineScroll = _registers[3] & 7;
            _startupDots = mode == 3 && screenX == 0 ? Math.Max(0, 92 + _fineScroll - dot) : 0;
            _windowStarted = _windowUsedThisLine;
            _windowStartX = _registers[11] - 7;
            _fetchTileX = _windowStarted ? Math.Max(0, screenX - _windowStartX) / 8 : (screenX + _fineScroll) / 8;
            _tilePixelOffset = _windowStarted ? Math.Max(0, screenX - _windowStartX) & 7 : (screenX + _fineScroll) & 7;
            while (_nextSprite < _lineSpriteCount && Math.Max(0, _lineSprites[_nextSprite].X - 8) < screenX)
                _nextSprite++;
        }
        _fetchPhase = _fetchDelay = _fetchPixelOffset = _fetchAddress = 0;
        _fetchLow = _fetchHigh = _fetchAttributes = _fetchTile = 0;
        _windowDiscard = 0;
        _windowFetch = false;
        _objectFetchIndex = -1;
        _objectFetchPhase = _objectFetchDelay = _objectFetchAddress = _objectFetched = 0;
        Array.Clear(_objectLow);
        Array.Clear(_objectHigh);
        if (current)
        {
            var fetch = state[(legacyLength + TransferSnapshotLength)..];
            _fetchPhase = fetch[0];
            _fetchDelay = fetch[1];
            _fetchPixelOffset = fetch[2];
            _fetchAddress = BinaryPrimitives.ReadUInt16LittleEndian(fetch[3..]);
            _fetchLow = fetch[5];
            _fetchHigh = fetch[6];
            _fetchAttributes = fetch[7];
            _windowFetch = (fetch[8] & 1) != 0;
            _statWriteDelay = (byte)((fetch[8] & 15) >> 1);
            _tileSelectGlitch = (fetch[8] & 16) != 0;
            _tileSelectPending = IsCgb && (fetch[8] & 128) != 0;
            _tileSelectSkipHigh = IsCgb && (fetch[37] & 128) != 0;
            _suppressWindowInsertion = !IsCgb && (fetch[8] & 32) != 0;
            _wxJustChanged = !IsCgb && (fetch[8] & 64) != 0;
            _objectFetchIndex = fetch[9] - 1;
            _objectFetchPhase = fetch[10];
            _objectFetchDelay = fetch[11];
            _objectFetchAddress = BinaryPrimitives.ReadUInt16LittleEndian(fetch[12..]);
            _objectFetched = BinaryPrimitives.ReadUInt16LittleEndian(fetch[14..]);
            fetch.Slice(16, 10).CopyTo(_objectLow);
            fetch.Slice(26, 10).CopyTo(_objectHigh);
            _fetchTile = fetch[36];
            _fetchRow = (byte)(fetch[37] & 7);
            _windowDiscard = (fetch[37] & 127) >> 3;
            if ((previousFetch || previousAddressTiming) && _fetchPhase == 1) PrepareTileNumber();
        }
        else if (_mode == 3 && _tilePixelsRemaining == 0)
        {
            _fetchPixelOffset = _tilePixelOffset;
            for (int i = 0; i < 6; i++) AdvanceBackgroundFetcher();
        }
        if (!current && _mode == 3)
            for (int i = 0; i < _nextSprite; i++) FetchObjectImmediately(i);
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
        ResetTransfer();
        _vramBank = 0;
        _bcps = 0;
        _ocps = 0;
        _objPriorityDmg = !ColorMode;
        _opri = _objPriorityDmg;
        _lineSpriteCount = 0;
        _windowUsedThisLine = false;
        _windowYMatched = false;
        _visibleScy = _scyDelay = 0;
        _previousMapBits = _mapDelay = _previousScx = _scxDelay = 0;
        _statSignal = false;
        _statWriteDelay = 0;
        _tileSelectGlitch = false;
        _tileSelectPending = false;
        _tileSelectSkipHigh = false;
        _tileSelectData = 0;
        _vblankInterrupt = false;
        _statInterrupt = false;
        if (IsCgb)
        {
            Array.Fill(_bgPaletteRam, (byte)0xFF);
            Array.Fill(_objPaletteRam, (byte)0xFF);
            if (DmgCompatibility)
            {
                // A grayscale boot palette is used when the boot ROM is skipped.
                ReadOnlySpan<byte> shades = [31, 21, 10, 0];
                for (int i = 0; i < shades.Length; i++)
                {
                    int color = shades[i] | (shades[i] << 5) | (shades[i] << 10);
                    for (int palette = 0; palette < 2; palette++)
                    {
                        int offset = (palette * 4 + i) * 2;
                        _objPaletteRam[offset] = (byte)color;
                        _objPaletteRam[offset + 1] = (byte)(color >> 8);
                    }
                    _bgPaletteRam[i * 2] = (byte)color;
                    _bgPaletteRam[i * 2 + 1] = (byte)(color >> 8);
                }
            }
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
        if (_scxDelay != 0) _scxDelay--;
        if (_mapDelay != 0) _mapDelay--;
        if (_statWriteDelay != 0 && --_statWriteDelay == 0) UpdateStatSignal();
        if (_scyDelay != 0 && --_scyDelay == 0) _visibleScy = _registers[2];
        if ((_registers[0] & LcdEnable) == 0)
        {
            _wxJustChanged = false;
            return;
        }

        if (_line == ScreenHeight && _dot == 3)
        {
            _vblankInterrupt = true;
            // Entering VBlank also pulses the OAM STAT source on the same cycle.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
            if (!_statSignal && (_registers[1] & 0x20) != 0) _statInterrupt = true;
        }

        if (_line < ScreenHeight)
        {
            // Line 0 pulses the OAM STAT source four dots after the frame wraps.
            if (_line == 0 && _dot == 3 && !_statSignal && (_registers[1] & 0x20) != 0)
                _statInterrupt = true;
            // OAM STAT precedes the next scanline's mode change by one T-cycle.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
            if (_line < ScreenHeight - 1 && _dot == DotsPerLine - 1
                && !_statSignal && (_registers[1] & 0x20) != 0)
            {
                _statInterrupt = true;
                _statSignal = true;
            }
            if (_dot == 0)
            {
                _windowUsedThisLine = false;
                // WY is sampled while the window is enabled at the start of the line.
                // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
                if (_line == _registers[10]) _windowYMatched = true;
                _screenX = 0;
                _lineSpriteCount = 0;
                ResetTransfer();
            }

            if (_line == 0 && _dot == 0)
                _windowLine = 0;

            // Mode 2 examines one OAM entry every two dots, in OAM order.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
            if (_dot < 80 && (_dot & 1) != 0 && _lineSpriteCount < 10)
                ScanSprite(_dot >> 1);

            if (_dot == 79)
            {
                _mode = 3;
                _fineScroll = _registers[3] & 7;
                _tilePixelOffset = _fineScroll;
                _fetchPixelOffset = _fineScroll;
                _discardFetch = true;
                _startupDots = 12 + _fineScroll;
                _transferEndDot = 252 + _fineScroll;
                UpdateStatSignal();
            }
            else if (_mode == 3)
            {
                TransferDot();
                _tileSelectGlitch = false;
                if (_screenX == ScreenWidth)
                {
                    _tileSelectPending = _tileSelectSkipHigh = false;
                    _mode = 0;
                    _transferEndDot = _dot + 1;
                    UpdateStatSignal();
                }
            }
        }

        _wxJustChanged = false;
        _dot++;
        if (_line == LinesPerFrame - 1 && _dot == 4)
            UpdateStatSignal();
        if (_dot < DotsPerLine)
            return;

        _dot = 0;
        _line++;
        if (_line == ScreenHeight)
        {
            _windowYMatched = false;
            _mode = 1;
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
        0x44 => VisibleLy,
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
        0x6C when IsCgb => (byte)(0xFE | (_opri ? 1 : 0)),
        _ => 0xFF
    };

    /// <summary>Write a PPU register by its low address byte (FF40-FF4B, plus CGB FF4F and FF68-FF6C).</summary>
    public void WriteRegister(byte address, byte value, bool doubleSpeed = false)
    {
        if (address == 0x40)
        {
            // CGB map selection reaches the fetcher one dot after the write.
            // Mealybug bg_map_change and win_map_change2 distinguish this phase.
            if (IsCgb && ((_registers[0] ^ value) & 0x48) != 0)
            {
                if (_mapDelay == 0) _previousMapBits = _registers[0];
                _mapDelay = 2;
            }
            // CGB-C can expose the tile index on the high-plane fetch after a
            // falling TILE_SEL edge during high address setup.
            // https://github.com/duysqubix/rubc/commit/cd9a1c002da6d99d757080a30a971b3cfe7b2623
            if (ColorMode && CgbRevisionC && !doubleSpeed && _mode == 3
                && ((_registers[0] & ~value) & 0x10) != 0 && _fetchDelay == 0 && _fetchPhase == 5)
            {
                _tileSelectPending = true;
                _tileSelectSkipHigh = true;
            }
            // At normal CGB speed only a falling TILE_SEL edge conflicts with a read.
            // Double-speed writes can conflict on either edge.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c
            if (IsCgb && _mode == 3 && ((_registers[0] ^ value) & 0x10) != 0
                && (doubleSpeed || (_registers[0] & 0x10) != 0)
                && _fetchDelay == 0 && _fetchPhase is 3 or 5)
                _tileSelectGlitch = true;
            var wasEnabled = (_registers[0] & LcdEnable) != 0;
            bool windowWasEnabled = (_registers[0] & WindowEnable) != 0;
            // Disabling the window during its initial fetch inhibits the DMG insertion glitch.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/sm83_cpu.c
            if (!IsCgb && windowWasEnabled && (value & WindowEnable) == 0 && _windowFetch)
                _suppressWindowInsertion = true;
            // On DMG, disabling objects aborts an in-progress object fetch.
            // https://github.com/LIJI32/SameBoy/blob/master/Core/memory.c
            if (!IsCgb && _objectFetchIndex >= 0 && (_registers[0] & ObjectsEnable) != 0
                && (value & ObjectsEnable) == 0)
            {
                _transferEndDot -= _stallDots;
                _objectFetchIndex = -1;
                _objectFetchPhase = _objectFetchDelay = _stallDots = 0;
            }
            _registers[0] = value;
            // Mealybug's CGB tests in DMG compatibility mode retain the Y condition.
            if (ColorMode && windowWasEnabled && (value & WindowEnable) == 0) _windowYMatched = false;
            var enabled = (value & LcdEnable) != 0;
            if (wasEnabled && !enabled)
            {
                _line = _dot = 0;
                _mode = 0;
                _windowLine = 0;
                _windowYMatched = false;
                ResetTransfer();
                _statSignal = false;
                _statWriteDelay = 0;
                _tileSelectGlitch = false;
                _tileSelectPending = _tileSelectSkipHigh = false;
                Array.Fill(_framebuffer, Shade(0));
            }
            else if (!wasEnabled && enabled)
            {
                _line = _dot = 0;
                _mode = 2;
                _windowLine = 0;
                ResetTransfer();
                _statSignal = false;
                UpdateStatSignal();
            }
            return;
        }

        if (address == 0x41)
        {
            _registers[1] = (byte)((_registers[1] & 0x07) | (value & 0x78));
            // DMG briefly enables every STAT interrupt source during a write.
            if (!IsCgb && LcdEnabled) _statWriteDelay = 4;
            UpdateStatSignal();
            return;
        }

        if (address == 0x44)
            return;
        if (address is 0x42 or 0x43 or 0x45 or 0x47 or 0x48 or 0x49 or 0x4A or 0x4B)
        {
            if (!IsCgb && address == 0x4B) _wxJustChanged = true;
            if (IsCgb && address == 0x43 && ((_registers[3] ^ value) & 0xF8) != 0)
            {
                // High SCX bits reach the CGB tile address one dot after the write.
                if (_scxDelay == 0) _previousScx = (byte)(_registers[3] & 0xF8);
                _scxDelay = 2;
            }
            if (!IsCgb && address == 0x4B && value != _registers[11] && _windowStarted
                && _windowFetch && _stallDots > 0 && _fetchPhase <= 1)
            {
                // Before the tile number is read, a WX change can cancel the
                // window fetch. After that read the tile stays queued.
                _windowStarted = _windowUsedThisLine = _windowFetch = false;
                _windowDiscard = _stallDots = _fetchDelay = _fetchPhase = 0;
                _fetchTileX = ((_screenX + _fineScroll) >> 3) & 31;
                _fetchPixelOffset = (_screenX + _fineScroll) & 7;
                PrepareTileNumber();
                FetchTileNumber();
                _fetchLow = _vram[FetchTileDataAddress()];
                _fetchHigh = _vram[FetchTileDataAddress() + 1];
                LoadFetchedTile(waitedForFifo: false);
            }
            var index = address - 0x40;
            if (index < _registers.Length)
                _registers[index] = value;
            // SCY reaches the CGB fetcher after two CPU T-cycles.
            // https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/the-comprehensive-game-boy-ppu-documentation.md#scy-ff42
            if (address == 0x42 && IsCgb) _scyDelay = doubleSpeed ? (byte)1 : (byte)2;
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
                // After boot OPRI remains writable, but priority stays latched.
                // https://github.com/gbdev/pandocs/blob/master/src/CGB_Registers.md#ff6c--opri-cgb-mode-only-object-priority-mode
                _opri = (value & 1) != 0;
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
    // LY resets early during the final VBlank line while the PPU remains in mode 1.
    private byte VisibleLy => (byte)(_line == LinesPerFrame - 1 && _dot >= 4 ? 0 : _line);
    private bool Coincidence => VisibleLy == _registers[5];

    private void UpdateStatSignal()
    {
        if (!LcdEnabled)
            return;
        var stat = _statWriteDelay != 0 ? (byte)0x78 : _registers[1];
        var signal = ((_mode == 0 && (stat & 0x08) != 0)
                   || (_mode == 1 && (stat & 0x10) != 0)
                   || (_mode == 2 && _line != 0 && (stat & 0x20) != 0)
                   || (Coincidence && (stat & 0x40) != 0));
        if (signal && !_statSignal)
            _statInterrupt = true;
        _statSignal = signal;
    }

    private void ScanSprite(int index)
    {
        var height = (_registers[0] & 0x04) != 0 ? 16 : 8;
        var top = _line + 16;
        var offset = index * 4;
        var y = _oam[offset];
        var x = _oam[offset + 1];
        if (top < y || top >= y + height)
            return;
        var sprite = new Sprite(y, x, _oam[offset + 2], _oam[offset + 3], index);
        var position = _lineSpriteCount++;
        while (position > 0 && _lineSprites[position - 1].X > x)
        {
            _lineSprites[position] = _lineSprites[position - 1];
            position--;
        }
        _lineSprites[position] = sprite;
    }

    private void ResetTransfer()
    {
        _tileSelectPending = _tileSelectSkipHigh = false;
        _startupDots = _stallDots = _nextSprite = _fineScroll = _fetchTileX = 0;
        _tilePixelsRemaining = _tilePixelOffset = 0;
        _fetchPhase = _fetchDelay = _fetchPixelOffset = _fetchAddress = 0;
        _fetchLow = _fetchHigh = _fetchAttributes = _fetchTile = _fetchRow = 0;
        _windowFetch = _discardFetch = false;
        _suppressWindowInsertion = false;
        _windowDiscard = 0;
        _objectFetchIndex = -1;
        _objectFetchPhase = _objectFetchDelay = _objectFetchAddress = _objectFetched = 0;
        _lastObjTile = short.MinValue;
        _lastObjWindow = _windowStarted = false;
        _windowStartX = 0;
        _lcdOffset = 0;
        _tileLow = _tileHigh = _tileAttributes = 0;
    }

    // perf-reviewed 2026-12-19: 30 frames / 10 objects, window on, best of 5:
    // DMG 19.69 -> 19.74 ms, CGB 27.64 -> 27.66 ms; window off 19.72 -> 19.84 /
    // 20.19 -> 20.41 ms respectively, 0 B. Timings vary between runs.
    // Release, 30 frames / 10 objects, window on: DMG 21.06 ms, CGB 27.88 ms, 0 B.
    private void TransferDot()
    {
        if (_stallDots > 0)
        {
            if (_windowFetch) AdvanceBackgroundFetcher();
            else if (_objectFetchIndex >= 0) AdvanceObjectFetcher();
            _stallDots--;
            if (_stallDots == 0) _windowFetch = false;
            return;
        }
        if (_startupDots > 0)
        {
            // Sample SCX at the start of the first visible fetch after the discarded tile.
            // https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/src/ppu/m3_scx_low_3_bits.asm
            if (!_discardFetch && !_windowFetch && _fetchPhase == (IsCgb ? 0 : 1) && _fetchTileX == (IsCgb ? 0 : 1))
                SampleFineScroll();
            if (_nextSprite < _lineSpriteCount)
            {
                Sprite sprite = _lineSprites[_nextSprite];
                // Objects clipped by the left edge can be fetched before the first visible pixel.
                if (sprite.X < 8 && _startupDots <= 8 - sprite.X + _fineScroll
                    && (IsCgb || (_registers[0] & ObjectsEnable) != 0))
                {
                    StartObjectFetch(sprite, _nextSprite++);
                    return;
                }
            }
            // WX 0–6 can match before the first visible pixel. The window
            // fetch starts here, and its off-screen pixels are subsequently discarded.
            if ((_registers[11] == 0 && _startupDots == 7 + _fineScroll && TryStartWindow(-7))
                || (_startupDots <= 7 && TryStartWindow(-_startupDots)))
            {
                _startupDots = 0;
                return;
            }
            if (_fetchPhase != 6 || _tilePixelsRemaining == 0) AdvanceBackgroundFetcher();
            _startupDots--;
            return;
        }
        var lcdc = _registers[0];
        if (!_windowStarted && _windowYMatched && (lcdc & WindowEnable) != 0
            && (_registers[11] == _screenX + 7
                || (!IsCgb && !_wxJustChanged && _registers[11] == _screenX + 6))
            && TryStartWindow(_screenX)) return;

        if (_windowDiscard > 0)
        {
            if (_fetchPhase != 6 || _tilePixelsRemaining == 0) AdvanceBackgroundFetcher();
            if (_tilePixelsRemaining != 0)
            {
                FetchBackgroundPixel(out _);
                _windowDiscard--;
            }
            return;
        }

        while (_nextSprite < _lineSpriteCount)
        {
            var sprite = _lineSprites[_nextSprite];
            var left = sprite.X - 8;
            if (Math.Max(0, left) > _screenX)
                break;
            _nextSprite++;
            if (sprite.X >= 168 || (!IsCgb && (lcdc & ObjectsEnable) == 0))
                continue;

            StartObjectFetch(sprite, _nextSprite - 1);
            return;
        }

        // A second WX match at a tile boundary inserts a zero-color BG pixel
        // without popping the window FIFO on DMG and CGB. The zero also lets
        // priority sprites through on CGB (Mealybug m3_wx_4_change_sprites).
        // https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/src/ppu/m3_wx_4_change_sprites.asm
        if (_fetchPhase != 6 || _tilePixelsRemaining == 0) AdvanceBackgroundFetcher();
        if (_tilePixelsRemaining == 0)
        {
            // Wait for the fetcher to fill the FIFO after a restart.
            _transferEndDot++;
            return;
        }
        // DMG can insert a zero pixel at WX even with the window disabled.
        // perf-reviewed 2026-12-19: 30 frames / 10 objects, DMG window on 20.09 -> 20.01 ms,
        // off 19.73 -> 20.33 ms, 0 B; CGB on 27.84 -> 27.85 ms, off 21.28 -> 20.24 ms.
        // https://github.com/LIJI32/SameBoy/issues/278
        if (!IsCgb && !_suppressWindowInsertion && _windowYMatched && (lcdc & WindowEnable) == 0
            && _registers[11] == _screenX + 7 && _fetchPhase == 0 && _tilePixelsRemaining == 8)
            RenderInsertedPixel();
        else if (_windowStarted && (lcdc & WindowEnable) != 0
            && _registers[11] - 7 == _screenX && _screenX != _windowStartX
            && _fetchPhase == 0 && _tilePixelsRemaining == 8)
            RenderInsertedPixel();
        else
            RenderPixel();
    }

    private void StartObjectFetch(Sprite sprite, int index)
    {
        // Pan Docs Rendering: six fetch dots plus the unfinished BG fetch in the first tile.
        int left = sprite.X - 8;
        bool inWindow = _windowStarted && left >= _windowStartX;
        int pixel = inWindow ? left - _windowStartX : left + _fineScroll;
        int tile = pixel >> 3;
        int penalty = sprite.X == 0 ? 11 : 6;
        if (sprite.X != 0 && (tile != _lastObjTile || inWindow != _lastObjWindow))
            penalty += Math.Max(0, 5 - (pixel & 7));
        _lastObjTile = tile;
        _lastObjWindow = inWindow;
        _objectFetchIndex = index;
        _objectFetchPhase = 0;
        _objectFetchDelay = penalty - 6;
        _objectFetchAddress = ObjectTileAddress(sprite);
        AdvanceObjectFetcher();
        _stallDots = penalty - 1;
        _transferEndDot += penalty;
    }

    private bool TryStartWindow(int x)
    {
        var lcdc = _registers[0];
        int windowX = _registers[11] - 7;
        if (_windowStarted || !_windowYMatched || (lcdc & WindowEnable) == 0
            || (!ColorMode && (lcdc & BackgroundEnable) == 0)
            || (windowX != x && (IsCgb || _wxJustChanged || x < 0 || windowX != x - 1))
            || (!IsCgb && _registers[11] == 166)
            || windowX >= ScreenWidth || (_windowUsedThisLine && windowX <= _windowStartX))
            return false;

        // A late DMG WX match can leave the LCD one pixel behind the PPU.
        // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
        if (!IsCgb && windowX == x - 1 && x > _lcdOffset) _lcdOffset++;
        // A second activation on the same scanline uses the next window row.
        if (_windowUsedThisLine) _windowLine = (_windowLine + 1) & 0xFF;
        _windowStarted = _windowUsedThisLine = true;
        _windowStartX = x;
        // WX=0 compares before the normal SCX latch. The current SCX bits
        // determine the clipped window's discard and restart timing.
        if (windowX == -7) _fineScroll = _registers[3] & 7;
        _windowDiscard = Math.Max(0, -windowX) + (windowX == -7 ? _fineScroll : 0);
        _fetchTileX = _tilePixelsRemaining = _tilePixelOffset = _fetchPixelOffset = 0;
        _fetchPhase = _fetchDelay = 0;
        _discardFetch = false;
        _windowFetch = true;
        // WX=0 with fractional SCX adds one dot to the window restart.
        // https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/src/ppu/m3_window_timing_wx_0.asm
        int penalty = windowX == -7 && _fineScroll != 0 ? 7 : 6;
        AdvanceBackgroundFetcher();
        _stallDots = penalty - 1;
        _transferEndDot += penalty;
        return true;
    }

    private void RenderInsertedPixel()
    {
        byte low = _tileLow, high = _tileHigh, attributes = _tileAttributes;
        int offset = _tilePixelOffset, remaining = _tilePixelsRemaining;
        _tileLow = _tileHigh = _tileAttributes = 0;
        RenderPixel();
        _tileLow = low; _tileHigh = high; _tileAttributes = attributes;
        _tilePixelOffset = offset; _tilePixelsRemaining = remaining;
    }

    // perf-reviewed 2026-12-19: 30 frames / 10 objects, best of five,
    // DMG 20.03 ms, CGB 28.14 ms, window on, 0 B; runs vary.
    private void RenderPixel()
    {
        var x = _screenX++;
        var bgRawColor = FetchBackgroundPixel(out var attr);
        if (ColorMode)
        {
            RenderCgbPixel(x, bgRawColor, attr);
            return;
        }

        if ((_registers[0] & BackgroundEnable) == 0)
            bgRawColor = 0;

        // Disabled DMG background supplies color index 0 to BGP.
        // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
        var finalColor = (_registers[7] >> (bgRawColor * 2)) & 3;
        int palette = 0;
        if ((_registers[0] & ObjectsEnable) != 0 && TryGetObjectColor(x, out var objectColor, out var behindBackground, out var objectPalette))
        {
            if (!behindBackground || bgRawColor == 0)
            {
                finalColor = objectColor;
                palette = 1 + objectPalette;
            }
        }

        int lcdX = x - _lcdOffset;
        int pixel = !DmgCompatibility ? Shade(finalColor)
            : palette == 0 ? _bgPaletteArgb[finalColor] : _objPaletteArgb[(palette - 1) * 4 + finalColor];
        _framebuffer[_line * ScreenWidth + lcdX] = pixel;
        if (x == ScreenWidth - 1)
        {
            // The LCD repeats its final pixel if the PPU finishes ahead of it.
            if (_lcdOffset != 0)
                _framebuffer.AsSpan(_line * ScreenWidth + lcdX + 1, _lcdOffset).Fill(pixel);
            // On DMG, WX=166 starts the window in HBlank and advances its row
            // without displaying a window pixel on this scanline.
            bool hiddenWindow = _windowYMatched && !_windowStarted && _registers[11] == 166
                && (_registers[0] & (WindowEnable | BackgroundEnable)) == (WindowEnable | BackgroundEnable);
            if (_windowUsedThisLine || hiddenWindow) _windowLine = (_windowLine + 1) & 0xFF;
        }
    }

    private int ObjectTileAddress(Sprite sprite)
    {
        int height = (_registers[0] & 0x04) != 0 ? 16 : 8;
        int row = (_line + 16 - sprite.Y) & (height - 1);
        if ((sprite.Flags & 0x40) != 0) row = height - 1 - row;
        int tile = height == 16 ? sprite.Tile & 0xFE : sprite.Tile;
        if (row >= 8) { tile++; row -= 8; }
        return tile * 16 + row * 2 + (ColorMode && (sprite.Flags & 0x08) != 0 ? VramBankSize : 0);
    }

    // perf-reviewed 2026-12-19: Release, 30 frames / 10 objects, best of 5.
    // DMG window on 20.69 -> 21.66 ms, off 20.37 -> 20.43 ms;
    // CGB on 28.41 -> 28.34 ms, off 21.55 -> 20.37 ms, 0 B. Runs vary.
    // Before: DMG 27.11 / CGB 17.56 ms; after OAM sampling: 27.22 / 19.01 ms,
    // 0 B. CGB runs varied from 17.56 to 30.18 ms across invocations.
    private void AdvanceObjectFetcher()
    {
        if (_objectFetchDelay > 0)
        {
            // The background fetcher continues while the object waits for alignment.
            if (_startupDots == 0 && (_fetchPhase != 6 || _tilePixelsRemaining == 0)) AdvanceBackgroundFetcher();
            _objectFetchDelay--;
            return;
        }
        // LCDC object size is sampled again for each bitplane read.
        // https://github.com/LIJI32/SameBoy/blob/master/Core/display.c
        if (_objectFetchPhase == 2)
        {
            // OAM search selects Y/X. Tile and attributes are read during
            // the object fetch, so DMA can change them after the search.
            Sprite sprite = _lineSprites[_objectFetchIndex];
            int offset = sprite.Index * 4;
            _lineSprites[_objectFetchIndex] = sprite with { Tile = _oam[offset + 2], Flags = _oam[offset + 3] };
        }
        // DMG samples the low plane one dot later than CGB in the size-change probes.
        int lowPhase = IsCgb ? 3 : 4;
        if (_objectFetchPhase == lowPhase || _objectFetchPhase == 5)
        {
            _objectFetchAddress = ObjectTileAddress(_lineSprites[_objectFetchIndex]);
            if (_objectFetchPhase == lowPhase) _objectLow[_objectFetchIndex] = _vram[_objectFetchAddress];
            else
            {
                _objectHigh[_objectFetchIndex] = _vram[_objectFetchAddress + 1];
                if (IsCgb) _tileSelectData = _objectHigh[_objectFetchIndex];
            }
        }
        if (++_objectFetchPhase == 6)
        {
            _objectFetched |= (ushort)(1 << _objectFetchIndex);
            _objectFetchIndex = -1;
            _objectFetchPhase = 0;
        }
    }

    private void FetchObjectImmediately(int index)
    {
        int address = ObjectTileAddress(_lineSprites[index]);
        _objectLow[index] = _vram[address];
        _objectHigh[index] = _vram[address + 1];
        if (IsCgb) _tileSelectData = _objectHigh[index];
        _objectFetched |= (ushort)(1 << index);
    }

    private void RenderCgbPixel(int x, int bgRawColor, byte attr)
    {
        var lcdc = _registers[0];
        var bgMasterPriority = (lcdc & BackgroundEnable) != 0;
        var bgPalette = attr & 0x07;
        var bgPriority = (attr & 0x80) != 0;
        var finalArgb = _bgPaletteArgb[bgPalette * 4 + bgRawColor];

        if ((lcdc & ObjectsEnable) != 0 && TryGetCgbObjectColor(x, out var objectArgb, out var objBehindBg))
        {
            if (!bgMasterPriority || bgRawColor == 0 || (!bgPriority && !objBehindBg))
                finalArgb = objectArgb;
        }

        _framebuffer[_line * ScreenWidth + x] = finalArgb;
        if (x == ScreenWidth - 1 && _windowUsedThisLine)
            _windowLine = (_windowLine + 1) & 0xFF;
    }

    private bool TryGetCgbObjectColor(int x, out int argb, out bool behindBackground)
    {
        var bestX = int.MaxValue;
        var bestIndex = int.MaxValue;
        var bestArgb = 0;
        var bestFlags = 0;
        for (int index = 0; index < _lineSpriteCount; index++)
        {
            if ((_objectFetched & (1 << index)) == 0) continue;
            var sprite = _lineSprites[index];
            var left = sprite.X - 8;
            var column = x - left;
            if ((uint)column >= 8 || sprite.X == 0 || sprite.X >= 168)
                continue;

            if ((sprite.Flags & 0x20) != 0)
                column = 7 - column;
            var bit = 7 - column;
            var raw = ((_objectLow[index] >> bit) & 1) | (((_objectHigh[index] >> bit) & 1) << 1);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AdvanceBackgroundFetcher()
    {
        if (_fetchDelay > 0) { _fetchDelay--; return; }
        if (_fetchPhase == 6)
        {
            if (_tilePixelsRemaining != 0) return;
            LoadFetchedTile(waitedForFifo: true);
            return;
        }

        if (_fetchPhase == 0) PrepareTileNumber();
        else if (_fetchPhase == 1) FetchTileNumber();
        else if (_fetchPhase is 2 or 4) FetchTileDataAddress();
        else if (_fetchPhase == 3) _fetchLow = ReadTilePlane(high: false);
        else if (_fetchPhase == 5)
        {
            _fetchHigh = ReadTilePlane(high: true);
            if (_tileSelectPending)
            {
                if (_tileSelectSkipHigh) _tileSelectSkipHigh = false;
                else
                {
                    _tileSelectPending = false;
                    if (_fetchTile < 0x80) _fetchHigh = _fetchTile;
                }
            }
        }
        _fetchPhase++;
        if (_fetchPhase == 6 && _discardFetch)
        {
            _discardFetch = false;
            _fetchPhase = _fetchTileX = 0;
            return;
        }
        if (_fetchPhase == 6 && _tilePixelsRemaining == 0) LoadFetchedTile(waitedForFifo: false);
    }

    private void SampleFineScroll()
    {
        int fineScroll = _registers[3] & 7;
        _startupDots += fineScroll - _fineScroll;
        _fineScroll = _tilePixelOffset = _fetchPixelOffset = fineScroll;
    }

    // perf-reviewed 2026-12-19: 30 frames / 10 objects, CGB window on 28.27 -> 29.17 ms,
    // off 20.45 -> 23.39 ms, DMG on 20.51 -> 21.10 ms, off 21.20 -> 20.98 ms.
    // Best of five, 0 B. CGB off varied from 23.39 to 29.04 ms across runs.
    private byte ReadTilePlane(bool high)
    {
        // DMG samples the low plane at the read and the high plane at address setup.
        // This phase split reduces the Mealybug SCY differences.
        // https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/the-comprehensive-game-boy-ppu-documentation.md#scy-ff42
        if (!IsCgb && !high)
        {
            int row = (_windowStarted ? _windowLine : _line + _registers[2]) & 7;
            _fetchAddress = (_fetchAddress & ~14) | (row * 2);
        }
        // https://github.com/mattcurrie/mealybug-tearoom-tests/blob/master/the-comprehensive-game-boy-ppu-documentation.md#tile_sel-bit-4
        if (_tileSelectGlitch)
        {
            if ((_registers[0] & 0x10) != 0) return _tileSelectData;
            byte data = _vram[_fetchAddress + (high ? 1 : 0)];
            if (CgbRevisionC && _fetchTile < 0x80)
            {
                _tileSelectData = data;
                return _fetchTile;
            }
            // CGB-D redirects a high-plane conflict to the low-plane address.
            // The redirected byte also remains on the bus for a later conflict.
            if (!CgbRevisionC && high) data = _vram[_fetchAddress];
            _tileSelectData = data;
            return data;
        }
        byte result = _vram[_fetchAddress + (high ? 1 : 0)];
        if (IsCgb && high) _tileSelectData = result;
        return result;
    }

    private void LoadFetchedTile(bool waitedForFifo)
    {
        _tileLow = _fetchLow;
        _tileHigh = _fetchHigh;
        _tileAttributes = _fetchAttributes;
        _tilePixelOffset = _fetchPixelOffset;
        _tilePixelsRemaining = 8 - _fetchPixelOffset;
        _fetchPixelOffset = _fetchPhase = 0;
        // The fetcher spends two dots sleeping before the next tile fetch.
        _fetchDelay = waitedForFifo ? 1 : 2;
    }

    // perf-reviewed 2026-12-19: 30 frames / 10 objects, window on,
    // DMG 20.08 -> 19.96 ms, CGB 27.63 -> 27.84 ms, 0 B (best of five; noisy).
    private void PrepareTileNumber()
    {
        // Pan Docs pixel_fifo: tile ID and CGB attributes are read before the two data bytes.
        var lcdc = _registers[0];
        // Window disable takes effect at the next tile fetch, retaining the tile counter.
        // https://github.com/gb-archive/mealybug-tearoom-tests-7/blob/master/the-comprehensive-game-boy-ppu-documentation.md
        if (_windowStarted && ((lcdc & WindowEnable) == 0 || (!ColorMode && (lcdc & BackgroundEnable) == 0)))
        {
            _windowStarted = false;
            // Background fetches resume at the screen position after the queued tile.
            _fetchTileX = ((_screenX + 8) >> 3) & 31;
        }
        var pixelY = _windowStarted ? _windowLine : (_line + (IsCgb ? _visibleScy : _registers[2])) & 0xFF;
        _fetchRow = (byte)(pixelY & 7);
        int mapLcdc = _mapDelay != 0 ? _previousMapBits : lcdc;
        var mapBase = _windowStarted
            ? ((mapLcdc & 0x40) != 0 ? 0x1C00 : 0x1800)
            : ((mapLcdc & 0x08) != 0 ? 0x1C00 : 0x1800);
        int scx = _scxDelay != 0 ? _previousScx : _registers[3];
        var tileX = (_fetchTileX + (_windowStarted ? 0 : scx >> 3)) & 31;
        var mapOffset = mapBase + ((pixelY >> 3) & 31) * 32 + tileX;
        _fetchAddress = mapOffset;
        _fetchTileX = (_fetchTileX + 1) & 31;
    }

    private void FetchTileNumber()
    {
        // perf-reviewed 2026-12-19: 30 frames / 10 objects, window on,
        // DMG 19.86 -> 19.89 ms, CGB 27.32 -> 27.33 ms, 0 B (best of five; noisy).
        // perf-reviewed 2026-12-19: 30 frames / 10 objects, DMG 27.04 -> 27.26 ms,
        // CGB 18.32 -> 18.65 ms, best of five, 0 B.
        // DMG samples the map row at the tile-number read.
        if (!_windowStarted && !IsCgb)
        {
            int y = (_line + _registers[2]) & 0xFF;
            _fetchAddress = (_fetchAddress & ~0x3E0) | ((y >> 3) << 5);
        }
        // DMG resolves the horizontal map address at the tile-number read.
        if (!IsCgb && !_windowStarted)
            _fetchAddress = (_fetchAddress & ~31) | ((_fetchTileX - 1 + (_registers[3] >> 3)) & 31);
        if (!IsCgb)
        {
            int mapSelect = _windowStarted ? 0x40 : 0x08;
            _fetchAddress = (_fetchAddress & 0x3FF) | ((_registers[0] & mapSelect) != 0 ? 0x1C00 : 0x1800);
        }
        // The first window tile on CGB samples WIN_MAP at the read.
        // Mealybug m3_lcdc_win_map_change distinguishes this from later tiles.
        else if (_windowStarted && _fetchTileX == 1)
            _fetchAddress = (_fetchAddress & 0x3FF) | ((_registers[0] & 0x40) != 0 ? 0x1C00 : 0x1800);
        _fetchTile = _vram[_fetchAddress];
        _fetchAttributes = ColorMode ? _vram[VramBankSize + _fetchAddress] : (byte)0;
    }

    private int FetchTileDataAddress()
    {
        // DMG and CGB-C sample SCY for each bitplane. CGB-D latches it at tile-number fetch.
        int row = IsCgb && !CgbRevisionC ? _fetchRow
            : (_windowStarted ? _windowLine : _line + (IsCgb ? _visibleScy : _registers[2])) & 7;
        if ((_fetchAttributes & 0x40) != 0) row = 7 - row;
        _fetchAddress = ((_registers[0] & 0x10) != 0 ? _fetchTile * 16 : 0x1000 + (sbyte)_fetchTile * 16)
            + ((_fetchAttributes & 0x08) != 0 ? VramBankSize : 0) + row * 2;
        return _fetchAddress;
    }

    private int FetchBackgroundPixel(out byte attr)
    {
        var bit = (_tileAttributes & 0x20) != 0 ? _tilePixelOffset : 7 - _tilePixelOffset;
        var rawColor = ((_tileLow >> bit) & 1) | (((_tileHigh >> bit) & 1) << 1);
        _tilePixelOffset = (_tilePixelOffset + 1) & 7;
        _tilePixelsRemaining--;
        attr = _tileAttributes;
        return rawColor;
    }

    private bool TryGetObjectColor(int x, out int color, out bool behindBackground, out int palette)
    {
        // DMG priority is smaller X first, then lower OAM index.
        var bestX = int.MaxValue;
        var bestIndex = int.MaxValue;
        var bestColor = 0;
        var bestFlags = 0;
        for (int index = 0; index < _lineSpriteCount; index++)
        {
            if ((_objectFetched & (1 << index)) == 0) continue;
            var sprite = _lineSprites[index];
            var left = sprite.X - 8;
            var column = x - left;
            if ((uint)column >= 8 || sprite.X == 0 || sprite.X >= 168)
                continue;

            if ((sprite.Flags & 0x20) != 0)
                column = 7 - column;
            var bit = 7 - column;
            var raw = ((_objectLow[index] >> bit) & 1) | (((_objectHigh[index] >> bit) & 1) << 1);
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
        palette = (bestFlags >> 4) & 1;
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
