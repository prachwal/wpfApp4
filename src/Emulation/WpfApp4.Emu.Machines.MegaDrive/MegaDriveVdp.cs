namespace WpfApp4.Emu.Machines.MegaDrive;

public sealed record MegaDriveVdpSnapshot(byte[] Vram, ushort[] Cram, ushort[] Vsram, byte[] Registers, uint[] Frame,
    ushort[] FifoData, ushort[] FifoAddress, byte[] FifoCode, byte FifoHead, byte FifoCount, uint Address,
    byte Code, ushort CommandFirst, bool CommandPending, ushort ReadBuffer, long LinePhase, int Line,
    int HCounter, bool HPending, bool VPending, bool SpriteOverflow, bool SpriteCollision,
    uint DmaSource, int DmaLength, byte DmaMode, byte DmaFillLow, bool DmaActive, long DmaRemainder,
    int InterruptAcknowledge, long FrameVersion, long DmaWordsProcessed, long Dma68kWordsProcessed, int VisibleLines,
    int LineRenderedX = 0, long VblankCount = 0);

/// <summary>Mode 5 VDP with word ports, a four-word FIFO, three DMA paths, layered tilemaps and linked sprites.</summary>
public sealed class MegaDriveVdp
{
    public const int Width = 320;
    public const int Height = 240;
    public const int MasterCyclesPerLine = 3420;
    private const int ActiveMasterCyclesPerLine = 2560;
    private readonly byte[] _vram = new byte[65536];
    private readonly ushort[] _cram = new ushort[64];
    private readonly ushort[] _vsram = new ushort[40];
    private readonly byte[] _registers = new byte[24];
    private readonly uint[] _frame = new uint[Width * Height];
    private readonly ushort[] _fifoData = new ushort[4], _fifoAddress = new ushort[4];
    private readonly byte[] _fifoCode = new byte[4];
    private readonly byte[] _indices = new byte[Width];
    private readonly bool[] _priorities = new bool[Width];
    private readonly bool[] _drawnSprites = new bool[Width];
    private byte _fifoHead, _fifoCount;
    private uint _address;
    private byte _code;
    private ushort _commandFirst;
    private bool _commandPending;
    private ushort _readBuffer;
    private long _linePhase;
    private int _line, _hCounter;
    private bool _hPending, _vPending, _spriteOverflow, _spriteCollision;
    private uint _dmaSource;
    private int _dmaLength;
    private byte _dmaMode, _dmaFillLow;
    private bool _dmaActive;
    private long _dmaRemainder;
    private int _interruptAcknowledge;
    private long _frameVersion;
    private long _dmaWordsProcessed;
    private long _dma68kWordsProcessed;
    private long _vblankCount;
    private int _visibleLines = 224;
    private int _lineRenderedX;
    private bool _isPal;
    private Func<uint, ushort>? _dmaReadWord;

    public ReadOnlyMemory<uint> Frame => _frame;
    public long FrameVersion => _frameVersion;
    public int Line => _line;
    public long LinePhase => _linePhase;
    public int InterruptLevel => _vPending && (_registers[1] & 0x20) != 0 ? 6 : _hPending && (_registers[0] & 0x10) != 0 ? 4 : 0;
    public bool VerticalInterruptPending => _vPending;
    public long VblankCount => _vblankCount;
    public bool DmaActive => _dmaActive;
    public int FifoCount => _fifoCount;
    public long DmaWordsProcessed => _dmaWordsProcessed;
    public long Dma68kWordsProcessed => _dma68kWordsProcessed;

    public void SetDmaRead(Func<uint, ushort> readWord) => _dmaReadWord = readWord ?? throw new ArgumentNullException(nameof(readWord));

    public MegaDriveVdpSnapshot Capture() => new((byte[])_vram.Clone(), (ushort[])_cram.Clone(), (ushort[])_vsram.Clone(),
        (byte[])_registers.Clone(), (uint[])_frame.Clone(), (ushort[])_fifoData.Clone(), (ushort[])_fifoAddress.Clone(),
        (byte[])_fifoCode.Clone(), _fifoHead, _fifoCount, _address, _code, _commandFirst, _commandPending, _readBuffer,
        _linePhase, _line, _hCounter, _hPending, _vPending, _spriteOverflow, _spriteCollision, _dmaSource, _dmaLength,
        _dmaMode, _dmaFillLow, _dmaActive, _dmaRemainder, _interruptAcknowledge, _frameVersion, _dmaWordsProcessed, _dma68kWordsProcessed, _visibleLines,
        _lineRenderedX, _vblankCount);

    public void Restore(MegaDriveVdpSnapshot s)
    {
        if (s.Vram.Length != _vram.Length || s.Cram.Length != _cram.Length || s.Vsram.Length != _vsram.Length || s.Registers.Length != _registers.Length || s.Frame.Length != _frame.Length)
            throw new ArgumentException("Invalid VDP snapshot.", nameof(s));
        s.Vram.CopyTo(_vram, 0); s.Cram.CopyTo(_cram, 0); s.Vsram.CopyTo(_vsram, 0); s.Registers.CopyTo(_registers, 0); s.Frame.CopyTo(_frame, 0);
        s.FifoData.CopyTo(_fifoData, 0); s.FifoAddress.CopyTo(_fifoAddress, 0); s.FifoCode.CopyTo(_fifoCode, 0);
        _fifoHead=s.FifoHead; _fifoCount=s.FifoCount; _address=s.Address; _code=s.Code; _commandFirst=s.CommandFirst;
        _commandPending=s.CommandPending; _readBuffer=s.ReadBuffer; _linePhase=s.LinePhase; _line=s.Line; _hCounter=s.HCounter;
        _hPending=s.HPending; _vPending=s.VPending; _spriteOverflow=s.SpriteOverflow; _spriteCollision=s.SpriteCollision;
        _dmaSource=s.DmaSource; _dmaLength=s.DmaLength; _dmaMode=s.DmaMode; _dmaFillLow=s.DmaFillLow;
        _dmaActive=s.DmaActive; _dmaRemainder=s.DmaRemainder; _interruptAcknowledge=s.InterruptAcknowledge; _frameVersion=s.FrameVersion; _dmaWordsProcessed=s.DmaWordsProcessed; _dma68kWordsProcessed=s.Dma68kWordsProcessed; _visibleLines=s.VisibleLines;
        _lineRenderedX = s.LineRenderedX; _vblankCount = s.VblankCount;
    }

    public void Reset()
    {
        Array.Clear(_vram); Array.Clear(_cram); Array.Clear(_vsram); Array.Clear(_registers); Array.Clear(_frame);
        Array.Clear(_fifoData); Array.Clear(_fifoAddress); Array.Clear(_fifoCode); _fifoHead = _fifoCount = 0;
        _address = 0; _code = 0; _commandFirst = _readBuffer = 0; _commandPending = false; _linePhase = 0;
        _line = _hCounter = 0; _hPending = _vPending = _spriteOverflow = _spriteCollision = false;
        _dmaSource = 0; _dmaLength = 0; _dmaMode = _dmaFillLow = 0; _dmaActive = false; _dmaRemainder = 0; _frameVersion = 0; _dmaWordsProcessed = _dma68kWordsProcessed = 0; _vblankCount = 0; _visibleLines = 224; _lineRenderedX = 0; _isPal = false;
    }

    public byte ReadByte(uint offset)
    {
        int port = (int)(offset & 0x1E);
        ushort value = port switch { 0x00 => ReadData(), 0x04 => ReadStatus(), 0x08 => ReadHvCounter(), _ => ReadStatus() };
        return (offset & 1) == 0 ? (byte)(value >> 8) : (byte)value;
    }

    public void WriteByte(uint offset, byte value)
    {
        int port = (int)(offset & 0x1E);
        if (port == 0x00) WriteData((ushort)(value | (value << 8)));
        else if (port == 0x04) WriteControlWord((ushort)(value | (value << 8)));
    }

    public ushort ReadWord(uint offset)
    {
        int port = (int)(offset & 0x1E);
        return port switch { 0x00 => ReadData(), 0x04 => ReadStatus(), 0x08 => ReadHvCounter(), _ => ReadStatus() };
    }

    public void WriteWord(uint offset, ushort value)
    {
        int port = (int)(offset & 0x1E);
        if (port == 0x00) WriteData(value);
        else if (port == 0x04) WriteControlWord(value);
    }

    public ushort AcknowledgeInterrupt(int level)
    {
        _interruptAcknowledge = level;
        if (level == 6) _vPending = false;
        else if (level == 4) _hPending = false;
        return (ushort)(24 + level);
    }

    public void Advance(long masterTicks, MegaDriveProfile profile)
    {
        _visibleLines = profile.VisibleLines;
        _isPal = profile.IsPal;
        long remaining = masterTicks;
        while (remaining > 0)
        {
            int untilLine = MasterCyclesPerLine - (int)_linePhase;
            int chunk = (int)Math.Min(remaining, untilLine);
            bool active = _line < profile.VisibleLines;
            int divisor = active ? 112 : 40; // approximate bus slot budget: display steals more VDP slots.
            if (_fifoCount == 0 && !_dmaActive)
            {
                _dmaRemainder = (_dmaRemainder + chunk) % divisor;
                _linePhase += chunk;
                remaining -= chunk;
            }
            else
            {
                remaining -= chunk;
                while (chunk > 0)
                {
                    int toSlot = divisor - (int)_dmaRemainder;
                    int step = Math.Min(chunk, toSlot);
                    _dmaRemainder += step;
                    _linePhase += step;
                    chunk -= step;
                    if (_dmaRemainder >= divisor)
                    {
                        _dmaRemainder -= divisor;
                        ProcessFifoWord();
                        ProcessDmaWord();
                    }
                }
            }
            if (_linePhase == MasterCyclesPerLine)
            {
                if (_line < profile.VisibleLines) FlushCurrentLine((_registers[12] & 1) != 0 ? 320 : 256);
                if (_line == profile.VisibleLines) { _vPending = true; _vblankCount++; }
                if (_hCounter-- <= 0) { _hCounter = _registers[10]; _hPending = true; }
                _linePhase = 0;
                _lineRenderedX = 0;
                if (++_line >= profile.LinesPerFrame) { _line = 0; _frameVersion++; }
            }
        }
    }

    private ushort ReadData()
    {
        ushort result = _readBuffer;
        _readBuffer = ReadMemory(_code, _address);
        _address = (_address + _registers[15]) & 0x1FFFF;
        _commandPending = false;
        return result;
    }

    private ushort ReadStatus()
    {
        ushort status = 0x0200;
        if (_fifoCount == 0) status |= 0x0100;
        if (_vPending) status |= 0x0080;
        if (_spriteOverflow) status |= 0x0040;
        if (_spriteCollision) status |= 0x0020;
        if (_line >= _visibleLines) status |= 0x0008;
        if (_line >= _visibleLines) status |= 0x0004;
        if (_dmaActive) status |= 0x0002;
        if (_interruptAcknowledge != 0) status |= 0x0001;
        _hPending = _vPending = _spriteOverflow = _spriteCollision = false;
        _commandPending = false;
        return status;
    }

    private ushort ReadHvCounter() => (ushort)((((uint)_line & 0xFF) << 8) | (uint)(_linePhase * 256 / MasterCyclesPerLine));

    private void WriteData(ushort value)
    {
        _commandPending = false;
        if ((_registers[1] & 0x10) != 0 && (_registers[23] & 0xC0) == 0x80) { StartFill(value); return; }
        if (_fifoCount == 4) return;
        int tail = (_fifoHead + _fifoCount) & 3;
        _fifoData[tail] = value; _fifoAddress[tail] = (ushort)_address; _fifoCode[tail] = _code; _fifoCount++;
        _address = (_address + _registers[15]) & 0x1FFFF;
    }

    private void WriteControlWord(ushort value)
    {
        if ((value & 0xC000) == 0x8000)
        {
            int register = (value >> 8) & 0x1F;
            if (register < _registers.Length)
            {
                FlushCurrentLineBeforeWrite();
                _registers[register] = (byte)value;
                if (register == 10) _hCounter = value & 0xFF;
            }
            _commandPending = false;
            return;
        }
        if (!_commandPending) { _commandFirst = value; _commandPending = true; return; }
        _address = (uint)((_commandFirst & 0x3FFF) | ((value & 3) << 14));
        _code = (byte)(((_commandFirst >> 14) & 3) | ((value >> 2) & 0x3C));
        _commandPending = false;
        if ((_code & 1) == 0)
        {
            // Odczyt: komenda ładuje bufor słowem spod adresu i przesuwa adres, więc kolejne odczyty dają kolejne słowa.
            _readBuffer = ReadMemory(_code, _address);
            _address = (_address + _registers[15]) & 0x1FFFF;
        }
        if ((_registers[1] & 0x10) != 0 && (_code & 0x20) != 0) StartDma();
    }

    private ushort ReadMemory(byte code, uint address) => code switch
    {
        0x00 => (ushort)((_vram[(address & 0xFFFF)] << 8) | _vram[(address + 1) & 0xFFFF]),
        0x04 => _vsram[(address >> 1) % _vsram.Length],
        0x08 => _cram[(address >> 1) & 63],
        _ => 0xFFFF
    };

    private void ProcessFifoWord()
    {
        if (_fifoCount == 0) return;
        int index = _fifoHead;
        WriteMemory(_fifoCode[index], _fifoAddress[index], _fifoData[index]);
        _fifoHead = (byte)((_fifoHead + 1) & 3); _fifoCount--;
    }

    private void WriteMemory(byte code, uint address, ushort value)
    {
        switch (code & 0x0F)
        {
            case 0x01: FlushCurrentLineBeforeWrite(); _vram[address & 0xFFFF] = (byte)(value >> 8); _vram[(address + 1) & 0xFFFF] = (byte)value; break;
            case 0x03: FlushCurrentLineBeforeWrite(); _cram[(address >> 1) & 63] = (ushort)(value & 0x0EEE); break;
            case 0x05: FlushCurrentLineBeforeWrite(); _vsram[(address >> 1) % _vsram.Length] = value; break;
            case 0x0D: FlushCurrentLineBeforeWrite(); _vram[address & 0xFFFF] = (byte)(value >> 8); _vram[(address + 1) & 0xFFFF] = (byte)value; break;
        }
    }

    private void StartDma()
    {
        _dmaLength = _registers[19] | (_registers[20] << 8);
        if (_dmaLength == 0) _dmaLength = 65536;
        _dmaSource = (uint)(_registers[21] | (_registers[22] << 8) | ((_registers[23] & 0x3F) << 16));
        _dmaMode = (byte)(_registers[23] >> 6);
        // Mode 2 (fill) starts only after the data-port seed write. Modes 0/1
        // are 68k-to-VDP transfers; mode 3 is VRAM copy.
        _dmaActive = _dmaMode is 0 or 1 or 3;
    }

    private void StartFill(ushort value)
    {
        FlushCurrentLineBeforeWrite();
        _dmaLength = _registers[19] | (_registers[20] << 8); if (_dmaLength == 0) _dmaLength = 65536;
        _dmaSource = 0; _dmaMode = 2; _dmaFillLow = (byte)value; _dmaActive = true;
        _vram[_address & 0xFFFF] = _dmaFillLow;
    }

    private void ProcessDmaWord()
    {
        if (!_dmaActive || _dmaLength <= 0) { _dmaActive = false; return; }
        byte increment = _registers[15];
        if (_dmaMode is 0 or 1)
        {
            ushort value = _dmaReadWord?.Invoke((_dmaSource << 1) & 0xFFFFFF) ?? 0xFFFF;
            WriteMemory(_code, _address, value);
            _dmaSource += 1;
        }
        else if (_dmaMode == 2)
        {
            FlushCurrentLineBeforeWrite();
            _vram[_address & 0xFFFF] = _dmaFillLow;
        }
        else if (_dmaMode == 3)
        {
            FlushCurrentLineBeforeWrite();
            byte source = _vram[_dmaSource & 0xFFFF]; _vram[_address & 0xFFFF] = source; _dmaSource++;
        }
        _address = (_address + increment) & 0x1FFFF;
        if (--_dmaLength <= 0) _dmaActive = false;
        _dmaWordsProcessed++;
        if (_dmaMode is 0 or 1) _dma68kWordsProcessed++;
    }

    private void FlushCurrentLineBeforeWrite()
    {
        if (_line >= _visibleLines || _linePhase <= 0) return;
        bool h40 = (_registers[12] & 1) != 0;
        int width = h40 ? 320 : 256;
        int targetX = _linePhase >= ActiveMasterCyclesPerLine ? width : (int)(_linePhase * width / ActiveMasterCyclesPerLine);
        FlushCurrentLine(targetX);
    }

    private void FlushCurrentLine(int targetX)
    {
        if (_line >= _visibleLines || _line >= Height) return;
        bool h40 = (_registers[12] & 1) != 0;
        int width = h40 ? 320 : 256;
        int toX = Math.Clamp(targetX, 0, width);
        if (_lineRenderedX >= toX) return;
        RenderLineSpan(_line, _isPal, _lineRenderedX, toX, width, h40);
        _lineRenderedX = toX;
    }

    private void RenderLineSpan(int line, bool isPal, int fromX, int toX, int width, bool h40)
    {
        int xOffset = (Width - width) / 2;
        int outputY = isPal ? line : line + 8;
        if (outputY < 0 || outputY >= Height) return;
        if (fromX == 0) Array.Clear(_drawnSprites);
        byte backdrop = (byte)(_registers[7] & 0x3F);
        Array.Fill(_indices, backdrop, xOffset + fromX, toX - fromX);
        Array.Clear(_priorities, xOffset + fromX, toX - fromX);
        // Tablica HScroll i VSRAM: wpis 0 = plane A, wpis 1 = plane B (plane B rysowany jest pierwszy, pod A).
        DrawPlane(_registers[4] << 13, line, fromX, toX, xOffset, 1);
        DrawPlane(_registers[2] << 10, line, fromX, toX, xOffset, 0);
        DrawWindow(line, fromX, toX, width, xOffset);
        DrawSprites(line, fromX, toX, width, xOffset, h40);
        int row = outputY * Width;
        if (fromX == 0 && xOffset > 0) Array.Fill(_frame, 0xFF000000u, row, xOffset);
        for (int x = fromX; x < toX; x++)
            _frame[row + xOffset + x] = Color(_indices[xOffset + x]);
        if (toX == width && xOffset > 0) Array.Fill(_frame, 0xFF000000u, row + xOffset + width, xOffset);
    }

    private void DrawPlane(int baseAddress, int line, int fromX, int toX, int xOffset, int plane)
    {
        int scrollAddress = ((_registers[13] & 0x3F) << 10) + plane * 2;
        int hScroll = (short)((_vram[scrollAddress & 0xFFFF] << 8) | _vram[(scrollAddress + 1) & 0xFFFF]);
        int vScroll = _vsram[plane] & 0x1FF;
        int scrollWidth = 32 << (_registers[16] & 3);
        int scrollHeight = 32 << ((_registers[16] >> 4) & 3);
        int y = (line + vScroll) & (scrollHeight * 8 - 1);
        int tileY = y >> 3, pixelY = y & 7;
        for (int x = fromX; x < toX; x++)
        {
            int sx = (x - hScroll) & (scrollWidth * 8 - 1);
            int tileX = sx >> 3;
            int map = (baseAddress + ((tileY * scrollWidth + tileX) * 2)) & 0xFFFF;
            ushort attr = (ushort)((_vram[map] << 8) | _vram[(map + 1) & 0xFFFF]);
            int px = sx & 7, py = pixelY;
            if ((attr & 0x0800) != 0) px = 7 - px;
            if ((attr & 0x1000) != 0) py = 7 - py;
            int tile = attr & 0x07FF;
            int tileByte = (tile * 32 + py * 4 + (px >> 1)) & 0xFFFF;
            byte packed = _vram[tileByte];
            byte color = (byte)(((px & 1) == 0 ? packed >> 4 : packed) & 15);
            if (color == 0) continue;
            int paletteIndex = ((attr >> 13) & 3) * 16 + color;
            int target = x + xOffset;
            bool high = (attr & 0x8000) != 0;
            if (high || !_priorities[target]) { _indices[target] = (byte)paletteIndex; _priorities[target] = high; }
        }
    }

    private void DrawWindow(int line, int fromX, int toX, int width, int xOffset)
    {
        if ((_registers[1] & 0x40) == 0) return;
        int horizontal = (_registers[17] & 0x1F) * 16;
        int vertical = (_registers[18] & 0x1F) * 8;
        bool right = (_registers[17] & 0x80) != 0;
        bool down = (_registers[18] & 0x80) != 0;
        if (down ? line < vertical : line >= vertical) return;
        int start = Math.Max(fromX, right ? horizontal : 0);
        int end = Math.Min(toX, right ? width : Math.Min(horizontal, width));
        for (int x = start; x < end; x++)
        {
            int map = (((_registers[3] & 0x3C) << 10) + ((line >> 3) * 64 + (x >> 3)) * 2) & 0xFFFF;
            ushort attr = (ushort)((_vram[map] << 8) | _vram[(map + 1) & 0xFFFF]);
            int px = x & 7, py = line & 7;
            if ((attr & 0x0800) != 0) px = 7 - px;
            if ((attr & 0x1000) != 0) py = 7 - py;
            byte packed = _vram[((attr & 0x7FF) * 32 + py * 4 + px / 2) & 0xFFFF];
            byte color = (byte)(((px & 1) == 0 ? packed >> 4 : packed) & 15);
            if (color == 0) continue;
            int target = x + xOffset;
            bool high = (attr & 0x8000) != 0;
            if (high || !_priorities[target])
            { _indices[target] = (byte)((((attr >> 13) & 3) * 16) + color); _priorities[target] = high; }
        }
    }

    private void DrawSprites(int line, int fromX, int toX, int width, int xOffset, bool h40)
    {
        int baseAddress = (_registers[5] & (h40 ? 0x7E : 0x7F)) << 9;
        int maximum = h40 ? 80 : 64, lineMaximum = h40 ? 20 : 16, drawn = 0;
        int entry = 0, visited = 0;
        while (visited++ < maximum)
        {
            int address = (baseAddress + entry * 8) & 0xFFFF;
            int y = (((_vram[address] << 8) | _vram[(address + 1) & 0xFFFF]) & 0x1FF) - 128;
            ushort sizeLink = (ushort)((_vram[(address + 2) & 0xFFFF] << 8) | _vram[(address + 3) & 0xFFFF]);
            int widthTiles = ((sizeLink >> 10) & 3) + 1;
            int heightTiles = ((sizeLink >> 8) & 3) + 1, next = sizeLink & 0x7F;
            int attrAddress = (address + 4) & 0xFFFF;
            ushort attr = (ushort)((_vram[attrAddress] << 8) | _vram[(attrAddress + 1) & 0xFFFF]);
            int xAddress = (address + 6) & 0xFFFF;
            int xPos = (((_vram[xAddress] << 8) | _vram[(xAddress + 1) & 0xFFFF]) & 0x1FF) - 128;
            if (line >= y && line < y + heightTiles * 8)
            {
                if (++drawn > lineMaximum) { _spriteOverflow = true; break; }
                int pxY = line - y;
                if ((attr & 0x1000) != 0) pxY = heightTiles * 8 - 1 - pxY;
                for (int px = 0; px < widthTiles * 8; px++)
                {
                    int targetX = xPos + px;
                    if (targetX < fromX || targetX >= toX || targetX < 0 || targetX >= width) continue;
                    int pxX = (attr & 0x0800) != 0 ? widthTiles * 8 - 1 - px : px;
                    int tileColumn = pxX >> 3, tileRow = pxY >> 3;
                    int tileIndex = (attr & 0x07FF) + tileColumn * heightTiles + tileRow;
                    byte packed = _vram[(tileIndex * 32 + (pxY & 7) * 4 + ((pxX & 7) >> 1)) & 0xFFFF];
                    byte color = (byte)(((pxX & 1) == 0 ? packed >> 4 : packed) & 15);
                    if (color == 0) continue;
                    int dest = xOffset + targetX;
                    if (_drawnSprites[dest]) _spriteCollision = true;
                    _drawnSprites[dest] = true;
                    if ((attr & 0x8000) != 0 || !_priorities[dest])
                    { _indices[dest] = (byte)((((attr >> 13) & 3) * 16) + color); _priorities[dest] = (attr & 0x8000) != 0; }
                }
            }
            if (next == 0 || next >= maximum) break;
            entry = next;
        }
    }

    private uint Color(byte index)
    {
        ushort value = _cram[index & 63];
        uint r = (uint)((value & 0x000E) >> 1) * 255 / 7;
        uint g = (uint)((value & 0x00E0) >> 5) * 255 / 7;
        uint b = (uint)((value & 0x0E00) >> 9) * 255 / 7;
        return 0xFF000000 | (r << 16) | (g << 8) | b;
    }
}
