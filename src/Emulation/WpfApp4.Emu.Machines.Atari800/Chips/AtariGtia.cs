using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Atari800.Chips;

/// <summary>Rejestry GTIA, tryby kolorów, nakładanie graczy i pocisków oraz zatrzaski kolizji.</summary>
public sealed class AtariGtia : IMemoryMapped
{
    public const int Width = 320;
    public const int Height = 192;
    private readonly byte[] _registers = new byte[0x20];
    private readonly byte[] _lineStartRegisters = new byte[0x20];
    private readonly byte[] _finalRegisters = new byte[0x20];
    private readonly byte[] _lineStartPlayers = new byte[4];
    private readonly byte[] _lineStartMissiles = new byte[4];
    private readonly byte[] _finalPlayers = new byte[4];
    private readonly byte[] _finalMissiles = new byte[4];
    private readonly byte[] _lineStartPlayerShiftRegisters = new byte[4];
    private readonly byte[] _lineStartMissileShiftRegisters = new byte[4];
    private readonly byte[] _lineStartPlayerShiftStates = new byte[4];
    private readonly byte[] _lineStartMissileShiftStates = new byte[4];
    private readonly byte[] _playerShiftStates = new byte[4];
    private readonly byte[] _missileShiftStates = new byte[4];
    private readonly byte[] _playerShiftRegisters = new byte[4];
    private readonly byte[] _missileShiftRegisters = new byte[4];
    private readonly List<TimedRegisterWrite> _lineWrites = [];
    private readonly List<TimedRegisterWrite> _carriedWrites = [];
    private readonly byte[] _collisions = new byte[16];
    private readonly uint[] _frame = new uint[Width * Height];
    private readonly byte[] _frameColorCodes = new byte[Width * Height];
    private readonly bool[] _frameHiresDots = new bool[Width * Height];
    private readonly bool[] _framePreserveLowLuminanceBits = new bool[Width * Height];
    private readonly byte[] _players = new byte[4];
    private readonly byte[] _missiles = new byte[4];
    private readonly bool[] _triggers = [true, true, true, true];
    private readonly bool[] _latchedTriggers = [true, true, true, true];
    private byte _consoleInput = 0x0F;
    private long _frameVersion;
    private int _cycleWithinLine, _lineWriteSequence;
    private bool _lineActive, _lineDrawn, _lineStateInitialized;

    public AtariGtia() : this(false) { }
    public AtariGtia(bool pal) => Pal = pal;
    public string Name => "Atari GTIA";
    public bool Pal { get; }
    public long FrameVersion => _frameVersion;
    public ReadOnlySpan<uint> Frame => _frame;
    public byte PriorityRegister => _registers[0x1B];

    public byte Read(uint offset)
    {
        var register = (int)(offset & 0x1F);
        if (register < 0x10) return _collisions[register];
        if (register is >= 0x10 and <= 0x13)
        {
            var trigger = register - 0x10;
            var inactive = (_registers[0x1D] & 0x04) != 0 ? _latchedTriggers[trigger] : _triggers[trigger];
            return inactive ? (byte)1 : (byte)0;
        }
        if (register == 0x14) return Pal ? (byte)0x01 : (byte)0x0F;
        if (register == 0x1F) return (byte)(_consoleInput & ~_registers[0x1F] & 0x0F);
        return 0xFF;
    }

    public void Write(uint offset, byte value)
    {
        var register = (int)(offset & 0x1F);
        var previousValue = _registers[register];
        _registers[register] = value;
        if (_lineActive) QueueTimedRegisterWrite(register, previousValue, value);
        if (register is >= 0x0D and <= 0x10) _players[register - 0x0D] = value;
        else if (register == 0x11) SetMissileLine(value);
        if (register == 0x1E) Array.Clear(_collisions);
    }

    public void SetTrigger(int index, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, 4u);
        _triggers[index] = !pressed;
        if ((_registers[0x1D] & 0x04) == 0 || pressed) _latchedTriggers[index] = !pressed;
    }

    public void SetConsole(byte activeLowBits) => _consoleInput = (byte)(activeLowBits & 0x0F);

    public void SetPlayerLine(int player, byte graphics, int y)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)player, 4u);
        var value = (_registers[0x1D] & 0x02) == 0 ? _registers[0x0D + player] : graphics;
        _players[player] = value;
        if (_lineActive) AddTimedWrite(0x0D + player, 0xFF, value, 3, updateRegister: false);
        _ = y;
    }

    public void SetPlayerDmaLine(int player, byte graphics, int scanline)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)player, 4u);
        if ((_registers[0x1D] & 0x02) == 0 || ((_registers[0x1C] & (0x10 << player)) != 0 && (scanline & 1) == 0)) return;
        _players[player] = graphics;
        if (_lineActive) AddTimedWrite(0x0D + player, 0xFF, graphics, 3, updateRegister: false);
    }

    public void SetMissileDmaLine(byte graphics, int scanline)
    {
        if ((_registers[0x1D] & 0x01) == 0) return;
        byte mask = 0;
        for (var missile = 0; missile < 4; missile++)
        {
            if ((_registers[0x1C] & (1 << missile)) != 0 && (scanline & 1) == 0) continue;
            _missiles[missile] = (byte)((graphics >> (missile * 2)) & 0x03);
            mask |= (byte)(0x03 << (missile * 2));
        }
        if (_lineActive && mask != 0) AddTimedWrite(0x11, mask, graphics, 3, updateRegister: false);
    }

    public void SetMissileLine(byte graphics)
    {
        if ((_registers[0x1D] & 0x01) == 0) graphics = _registers[0x11];
        for (var missile = 0; missile < 4; missile++) _missiles[missile] = (byte)((graphics >> (missile * 2)) & 0x03);
        if (_lineActive) AddTimedWrite(0x11, 0xFF, graphics, 3);
    }

    public void BeginLine(int y)
    {
        if (_lineActive)
        {
            if (_lineDrawn) CarryWritesToNextLine(0);
            else AdvanceUnrenderedLine();
        }
        if (!_lineStateInitialized)
        {
            Array.Copy(_registers, _lineStartRegisters, _registers.Length);
            Array.Copy(_players, _lineStartPlayers, _players.Length);
            Array.Copy(_missiles, _lineStartMissiles, _missiles.Length);
            Array.Copy(_playerShiftRegisters, _lineStartPlayerShiftRegisters, _playerShiftRegisters.Length);
            Array.Copy(_missileShiftRegisters, _lineStartMissileShiftRegisters, _missileShiftRegisters.Length);
            Array.Copy(_playerShiftStates, _lineStartPlayerShiftStates, _playerShiftStates.Length);
            Array.Copy(_missileShiftStates, _lineStartMissileShiftStates, _missileShiftStates.Length);
            _lineStateInitialized = true;
        }
        _lineWrites.Clear();
        _lineWrites.AddRange(_carriedWrites);
        _carriedWrites.Clear();
        _cycleWithinLine = 0;
        if ((_lineStartRegisters[0x1D] & 0x02) == 0) Array.Copy(_lineStartRegisters, 0x0D, _lineStartPlayers, 0, 4);
        if ((_lineStartRegisters[0x1D] & 0x01) == 0)
            for (var missile = 0; missile < 4; missile++)
                _lineStartMissiles[missile] = (byte)((_lineStartRegisters[0x11] >> (missile * 2)) & 0x03);
        _lineActive = false;
        _lineActive = true;
        _lineDrawn = false;
        _ = y;
    }

    public void DrawPlayfieldLine(int y, ReadOnlySpan<byte> pixels, bool highResolutionText = false, int? collisionScanline = null)
    {
        if ((uint)y >= Height) return;
        DrawLine(y, collisionScanline ?? y + 8, pixels, highResolutionText);
    }

    public void DrawCollisionLine(int scanline, ReadOnlySpan<byte> pixels, bool highResolutionText = false, bool allowVerticalBlank = false)
    {
        DrawLine(-1, scanline, pixels, highResolutionText, allowVerticalBlank);
    }

    private void DrawLine(int y, int collisionScanline, ReadOnlySpan<byte> pixels, bool highResolutionText, bool allowVerticalBlank = false)
    {
        var replayWrites = _lineActive;
        var writeIndex = 0;
        if (replayWrites)
        {
            Array.Copy(_registers, _finalRegisters, _registers.Length);
            Array.Copy(_players, _finalPlayers, _players.Length);
            Array.Copy(_missiles, _finalMissiles, _missiles.Length);
            Array.Copy(_lineStartRegisters, _registers, _registers.Length);
            Array.Copy(_lineStartPlayers, _players, _players.Length);
            Array.Copy(_lineStartMissiles, _missiles, _missiles.Length);
            Array.Copy(_lineStartPlayerShiftRegisters, _playerShiftRegisters, _playerShiftRegisters.Length);
            Array.Copy(_lineStartMissileShiftRegisters, _missileShiftRegisters, _missileShiftRegisters.Length);
            Array.Copy(_lineStartPlayerShiftStates, _playerShiftStates, _playerShiftStates.Length);
            Array.Copy(_lineStartMissileShiftStates, _missileShiftStates, _missileShiftStates.Length);
            _lineWrites.Sort(static (left, right) => left.EffectiveX != right.EffectiveX
                ? left.EffectiveX.CompareTo(right.EffectiveX)
                : left.Sequence.CompareTo(right.Sequence));
        }

        var row = y < 0 ? Span<uint>.Empty : _frame.AsSpan(y * Width, Width);
        var sourceOffset = pixels.Length > Width ? 32 : 0; // Bufor ANTIC zachowuje 16 taktów koloru na lewy overscan.
        // Klatka 320 px zaczyna się na lewej krawędzi normalnego playfielda ($30); kolizje obejmują zakres $22–$DD.
        const int playfieldStartX = 0x30 * 2;
        const int collisionStartX = 0x22 * 2;
        const int collisionEndX = 0xDD * 2;
        var firstX = -playfieldStartX;
        var endX = AtariAntic.CyclesPerLine * 4 - playfieldStartX;
        var highResolutionEnabled = highResolutionText;
        var modeNineOrElevenExitX = -1;
        for (var x = firstX; x < endX; x++)
        {
            while (replayWrites && writeIndex < _lineWrites.Count && _lineWrites[writeIndex].EffectiveX <= x)
            {
                var write = _lineWrites[writeIndex++];
                var previousMode = write.Register == 0x1B ? _registers[0x1B] >> 6 : -1;
                ApplyTimedWrite(write);
                if (previousMode is 1 or 3 && (_registers[0x1B] >> 6) == 0)
                    modeNineOrElevenExitX = x;
            }

            var specialMode = _registers[0x1B] >> 6;
            var modeNineOrElevenExitBlank = modeNineOrElevenExitX >= 0
                && x >= modeNineOrElevenExitX
                && x < modeNineOrElevenExitX + 2;
            var replayModeNineOrElevenData = modeNineOrElevenExitX >= 0
                && x >= modeNineOrElevenExitX + 2
                && x < modeNineOrElevenExitX + 4;
            if (specialMode != 0) highResolutionEnabled = false;
            var useHighResolutionPlayfield = highResolutionEnabled && specialMode == 0;
            var detectPlayfieldCollisions = specialMode is not 1 and not 3;
            var background = _registers[0x1A];
            var sourceX = x + sourceOffset - (replayModeNineOrElevenData ? 2 : 0);
            var pf = sourceX >= 0 && sourceX < pixels.Length ? (byte)(pixels[sourceX] & 0x0F) : (byte)0;
            if (modeNineOrElevenExitBlank)
            {
                pf = 0;
            }
            else if (specialMode != 0)
                pf = highResolutionText
                    ? DecodeMode10Pixel(pixels, sourceX - (specialMode == 2 ? 2 : 0))
                    : DecodeLowResolutionSpecialPixel(pixels, sourceX - (specialMode == 2 ? 2 : 0));
            else if (highResolutionText && !highResolutionEnabled)
            {
                var pairSourceX = sourceX & ~1;
                var firstBit = pairSourceX >= 0 && pairSourceX < pixels.Length ? (pixels[pairSourceX] >> 1) & 1 : 0;
                var secondBit = pairSourceX + 1 >= 0 && pairSourceX + 1 < pixels.Length ? (pixels[pairSourceX + 1] >> 1) & 1 : 0;
                pf = (byte)(((firstBit << 1) | secondBit) + 1);
            }
            var playfield = modeNineOrElevenExitBlank
                ? background
                : highResolutionText && specialMode != 0
                ? pf
                : useHighResolutionPlayfield
                ? pf == 0 ? _registers[0x18] : (byte)((_registers[0x18] & 0xF0) | (_registers[0x17] & 0x0E))
                : pf == 0 || pf > 10 ? background : _registers[0x15 + pf];
            var rasterX = x + playfieldStartX;
            var firstColorPixel = (rasterX & 1) == 0;
            if (firstColorPixel) LoadTriggeredGraphics(rasterX);
            var playerMask = CurrentPlayerMask();
            var missileMask = CurrentMissileMask();
            var collisionMask = specialMode == 2
                ? pf >= 4 && (pf & 0x0C) != 0x08 ? (byte)(1 << (pf & 0x03)) : (byte)0
                : useHighResolutionPlayfield ? pf != 0 ? (byte)0x04 : (byte)0 : pf is >= 1 and <= 4 ? (byte)(1 << (pf - 1)) : (byte)0;
            var detectCollisions = collisionScanline is >= 8 and <= 247 || allowVerticalBlank;
            if (detectCollisions && rasterX >= collisionStartX && rasterX <= collisionEndX && playerMask != 0)
            {
                for (var p = 0; p < 4; p++)
                {
                    if ((playerMask & (1 << p)) == 0) continue;
                    if (detectPlayfieldCollisions)
                        _collisions[p + 4] |= collisionMask;
                    for (var other = 0; other < 4; other++)
                        if (other != p && (playerMask & (1 << other)) != 0) _collisions[p + 12] |= (byte)(1 << other);
                    for (var missile = 0; missile < 4; missile++)
                        if ((missileMask & (1 << missile)) != 0)
                            _collisions[missile + 8] |= (byte)(1 << p);
                }
            }
            if (detectCollisions && rasterX >= collisionStartX && rasterX <= collisionEndX && missileMask != 0 && detectPlayfieldCollisions)
                for (var m = 0; m < 4; m++)
                    if ((missileMask & (1 << m)) != 0) _collisions[m] |= collisionMask;

            var color = SelectColor(pf, playfield, playerMask, missileMask, useHighResolutionPlayfield);
            if (y >= 0 && (uint)x < Width)
            {
                row[x] = AtariPalette.ToArgb(color, (_registers[0x1B] >> 6) == 1, Pal);
                var frameIndex = y * Width + x;
                _frameColorCodes[frameIndex] = color;
                _frameHiresDots[frameIndex] = useHighResolutionPlayfield;
                _framePreserveLowLuminanceBits[frameIndex] = (_registers[0x1B] >> 6) == 1;
            }
            if (!firstColorPixel) AdvanceGraphicsShiftRegisters();
        }
        if (y == Height - 1) _frameVersion++;
        if (replayWrites)
        {
            Array.Copy(_registers, _lineStartRegisters, _registers.Length);
            Array.Copy(_players, _lineStartPlayers, _players.Length);
            Array.Copy(_missiles, _lineStartMissiles, _missiles.Length);
            Array.Copy(_playerShiftRegisters, _lineStartPlayerShiftRegisters, _playerShiftRegisters.Length);
            Array.Copy(_missileShiftRegisters, _lineStartMissileShiftRegisters, _missileShiftRegisters.Length);
            Array.Copy(_playerShiftStates, _lineStartPlayerShiftStates, _playerShiftStates.Length);
            Array.Copy(_missileShiftStates, _lineStartMissileShiftStates, _missileShiftStates.Length);
            Array.Copy(_finalRegisters, _registers, _registers.Length);
            Array.Copy(_finalPlayers, _players, _players.Length);
            Array.Copy(_finalMissiles, _missiles, _missiles.Length);
            CarryWritesToNextLine(writeIndex);
            _lineDrawn = true;
        }
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(_lineStartRegisters);
        Array.Clear(_finalRegisters);
        Array.Clear(_lineStartPlayers);
        Array.Clear(_lineStartMissiles);
        Array.Clear(_finalPlayers);
        Array.Clear(_finalMissiles);
        Array.Clear(_lineStartPlayerShiftRegisters);
        Array.Clear(_lineStartMissileShiftRegisters);
        Array.Clear(_lineStartPlayerShiftStates);
        Array.Clear(_lineStartMissileShiftStates);
        Array.Clear(_playerShiftStates);
        Array.Clear(_missileShiftStates);
        Array.Clear(_playerShiftRegisters);
        Array.Clear(_missileShiftRegisters);
        _lineWrites.Clear();
        _carriedWrites.Clear();
        _lineWriteSequence = 0;
        _cycleWithinLine = 0;
        _lineActive = false;
        _lineDrawn = false;
        _lineStateInitialized = false;
        Array.Clear(_collisions);
        Array.Clear(_frameColorCodes);
        Array.Clear(_frameHiresDots);
        Array.Clear(_framePreserveLowLuminanceBits);
        Array.Clear(_players);
        Array.Clear(_missiles);
        Array.Fill(_frame, AtariPalette.ToArgb(0));
        Array.Fill(_triggers, true);
        Array.Fill(_latchedTriggers, true);
        _consoleInput = 0x0F;
        _frameVersion = 0;
    }

    public void CopyCompositeFrameTo(Span<uint> argb, bool xl)
    {
        if (argb.Length != _frame.Length)
            throw new ArgumentException("Bufor musi mieć rozmiar klatki Atari GTIA.", nameof(argb));
        if (Pal)
        {
            AtariCompositeVideo.DecodePalFrame(_frameColorCodes, argb, Width, Height,
                _framePreserveLowLuminanceBits, _frameHiresDots);
            return;
        }

        for (var y = 0; y < Height; y++)
        {
            var start = y * Width;
            AtariCompositeVideo.DecodeNtscLine(
                _frameColorCodes.AsSpan(start, Width), _frameHiresDots.AsSpan(start, Width), argb.Slice(start, Width), xl);
        }
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        _cycleWithinLine = (_cycleWithinLine + (int)(cycles % AtariAntic.CyclesPerLine)) % AtariAntic.CyclesPerLine;
    }

    public void SynchronizeCycle(int cycle) => _cycleWithinLine = cycle;

    private void QueueTimedRegisterWrite(int register, byte previousValue, byte value)
    {
        if (register <= 0x07)
        {
            AddTimedWrite(register, 0xFF, value, 5);
            return;
        }

        if (register is >= 0x08 and <= 0x0C)
        {
            AddTimedWrite(register, 0xFF, value, 0);
            return;
        }

        if (register is >= 0x0D and <= 0x10)
        {
            AddTimedWrite(register, 0xFF, value, 3);
            return;
        }

        if (register == 0x11) return;

        if (register is >= 0x12 and <= 0x1A)
        {
            AddTimedWrite(register, 0xFF, value, 1);
            return;
        }

        if (register != 0x1B) return;
        var changed = (byte)(previousValue ^ value);
        if ((changed & 0x3F) != 0) AddTimedWrite(register, 0x3F, value, 2);
        if ((changed & 0xC0) != 0)
        {
            var previousMode = previousValue >> 6;
            var nextMode = value >> 6;
            var delay = previousMode == 0 && nextMode == 2 || (previousMode is 1 or 3) && nextMode == 0 ? 3 : 4;
            AddTimedWrite(register, 0xC0, value, delay);
        }
    }

    private void AddTimedWrite(int register, byte mask, byte value, int delayColorClocks, bool updateRegister = true)
    {
        var effectiveX = 4 * _cycleWithinLine - 100 + delayColorClocks * 2;
        _lineWrites.Add(new TimedRegisterWrite(effectiveX, register, mask, value, _lineWriteSequence++, updateRegister));
    }

    private void ApplyTimedWrite(TimedRegisterWrite write)
    {
        if (write.UpdateRegister)
            _registers[write.Register] = (byte)((_registers[write.Register] & ~write.Mask) | (write.Value & write.Mask));
        if (write.Register is >= 0x0D and <= 0x10)
            _players[write.Register - 0x0D] = write.Value;
        else if (write.Register == 0x11)
            for (var missile = 0; missile < 4; missile++)
                if ((write.Mask & (0x03 << (missile * 2))) != 0)
                    _missiles[missile] = (byte)((write.Value >> (missile * 2)) & 0x03);
    }

    private void AdvanceUnrenderedLine()
    {
        Array.Copy(_registers, _finalRegisters, _registers.Length);
        Array.Copy(_players, _finalPlayers, _players.Length);
        Array.Copy(_missiles, _finalMissiles, _missiles.Length);
        Array.Copy(_lineStartRegisters, _registers, _registers.Length);
        Array.Copy(_lineStartPlayers, _players, _players.Length);
        Array.Copy(_lineStartMissiles, _missiles, _missiles.Length);
        Array.Copy(_lineStartPlayerShiftRegisters, _playerShiftRegisters, _playerShiftRegisters.Length);
        Array.Copy(_lineStartMissileShiftRegisters, _missileShiftRegisters, _missileShiftRegisters.Length);
        Array.Copy(_lineStartPlayerShiftStates, _playerShiftStates, _playerShiftStates.Length);
        Array.Copy(_lineStartMissileShiftStates, _missileShiftStates, _missileShiftStates.Length);
        _lineWrites.Sort(static (left, right) => left.EffectiveX != right.EffectiveX
            ? left.EffectiveX.CompareTo(right.EffectiveX)
            : left.Sequence.CompareTo(right.Sequence));

        var writeIndex = 0;
        for (var rasterX = 0; rasterX < AtariAntic.CyclesPerLine * 4; rasterX++)
        {
            var x = rasterX - 0x30 * 2;
            while (writeIndex < _lineWrites.Count && _lineWrites[writeIndex].EffectiveX <= x)
                ApplyTimedWrite(_lineWrites[writeIndex++]);

            if ((rasterX & 1) == 0) LoadTriggeredGraphics(rasterX);
            else AdvanceGraphicsShiftRegisters();
        }

        Array.Copy(_registers, _lineStartRegisters, _registers.Length);
        Array.Copy(_players, _lineStartPlayers, _players.Length);
        Array.Copy(_missiles, _lineStartMissiles, _missiles.Length);
        Array.Copy(_playerShiftRegisters, _lineStartPlayerShiftRegisters, _playerShiftRegisters.Length);
        Array.Copy(_missileShiftRegisters, _lineStartMissileShiftRegisters, _missileShiftRegisters.Length);
        Array.Copy(_playerShiftStates, _lineStartPlayerShiftStates, _playerShiftStates.Length);
        Array.Copy(_missileShiftStates, _lineStartMissileShiftStates, _missileShiftStates.Length);
        Array.Copy(_finalRegisters, _registers, _registers.Length);
        Array.Copy(_finalPlayers, _players, _players.Length);
        Array.Copy(_finalMissiles, _missiles, _missiles.Length);
        CarryWritesToNextLine(writeIndex);
        _lineActive = false;
    }

    private void CarryWritesToNextLine(int firstUnappliedWrite)
    {
        var lineWidth = AtariAntic.CyclesPerLine * 4 - 0x30 * 2;
        for (var index = firstUnappliedWrite; index < _lineWrites.Count; index++)
            _carriedWrites.Add(_lineWrites[index] with { EffectiveX = _lineWrites[index].EffectiveX - lineWidth });
        _lineWrites.Clear();
    }

    private readonly record struct TimedRegisterWrite(int EffectiveX, int Register, byte Mask, byte Value, int Sequence, bool UpdateRegister);

    private byte SelectColor(byte playfield, byte playfieldColor, int playerMask, int missileMask, bool highResolutionText)
    {
        var specialMode = _registers[0x1B] >> 6;
        if (specialMode is 1 or 3)
        {
            var specialColor = GtiaSpecialColor(specialMode, playfield);
            var specialPriority = _registers[0x1B];
            var specialFifthPlayer = (specialPriority & 0x10) != 0;
            var specialMulticolor = (specialPriority & 0x20) != 0;
            var players = playerMask | (specialFifthPlayer ? 0 : missileMask);
            if ((players & 0x03) != 0)
            {
                specialColor = (players & 0x01) != 0 ? _registers[0x12] : _registers[0x13];
                if (specialMulticolor && (players & 0x03) == 0x03) specialColor |= _registers[0x13];
                return specialColor;
            }
            if ((players & 0x0C) != 0)
            {
                specialColor = (players & 0x04) != 0 ? _registers[0x14] : _registers[0x15];
                if (specialMulticolor && (players & 0x0C) == 0x0C) specialColor |= _registers[0x15];
                return specialColor;
            }
            if (specialFifthPlayer && missileMask != 0)
            {
                var fifthPlayerColor = _registers[0x19];
                return specialMode == 1
                    ? (byte)(fifthPlayerColor | (playfield & 0x0F))
                    : (byte)(playfield == 0 ? fifthPlayerColor & 0xF0 : fifthPlayerColor | (playfield << 4));
            }
            return specialColor;
        }

        if (specialMode == 2)
        {
            if (playfield <= 3)
                return SelectPriorityColor(0, _registers[0x1A], playerMask | (1 << playfield), missileMask, false);
            if (playfield is >= 4 and <= 7 or >= 12 and <= 15)
            {
                var playfieldIndex = playfield & 0x03;
                return SelectPriorityColor((byte)(playfieldIndex + 1), _registers[0x16 + playfieldIndex], playerMask, missileMask, false);
            }
            return SelectPriorityColor(0, _registers[0x1A], playerMask, missileMask, false);
        }

        var priority = _registers[0x1B];
        if ((priority & 0x1F) == 0x18 && (playfield == 1 || playfield == 2) && playerMask != 0 && missileMask != 0)
        {
            var fifthPlayerColor = _registers[0x19];
            return highResolutionText && playfield != 0
                ? (byte)((fifthPlayerColor & 0xF0) | (playfieldColor & 0x0E))
                : fifthPlayerColor;
        }

        return SelectPriorityColor(playfield, playfieldColor, playerMask, missileMask, highResolutionText);
    }

    private byte SelectPriorityColor(byte playfield, byte playfieldColor, int playerMask, int missileMask, bool highResolutionText)
    {
        var priority = _registers[0x1B];
        var fifthPlayer = (priority & 0x10) != 0;
        var multicolor = (priority & 0x20) != 0;
        var p0 = (playerMask & 1) != 0 || !fifthPlayer && (missileMask & 1) != 0;
        var p1 = (playerMask & 2) != 0 || !fifthPlayer && (missileMask & 2) != 0;
        var p2 = (playerMask & 4) != 0 || !fifthPlayer && (missileMask & 4) != 0;
        var p3 = (playerMask & 8) != 0 || !fifthPlayer && (missileMask & 8) != 0;
        var pfIndex = highResolutionText ? 2 : playfield - 1;
        var pf0 = pfIndex == 0;
        var pf1 = pfIndex == 1;
        var pf2 = pfIndex == 2;
        var pf3 = pfIndex == 3 || fifthPlayer && missileMask != 0;
        var pri0 = (priority & 0x01) != 0;
        var pri1 = (priority & 0x02) != 0;
        var pri2 = (priority & 0x04) != 0;
        var pri3 = (priority & 0x08) != 0;
        var pri01 = pri0 || pri1;
        var pri12 = pri1 || pri2;
        var pri23 = pri2 || pri3;
        var pri03 = pri0 || pri3;
        var p01 = p0 || p1;
        var p23 = p2 || p3;
        var pf01 = pf0 || pf1;
        var pf23 = pf2 || pf3;
        var sf3 = pf3 && !(p23 && pri03) && !(p01 && !pri2);
        var sp0 = p0 && !(pf01 && pri23) && !(pri2 && pf23);
        var sp1 = p1 && !(pf01 && pri23) && !(pri2 && pf23) && (!p0 || multicolor);
        var sp2 = p2 && !p01 && !(pf23 && pri12) && !(pf01 && !pri0);
        var sp3 = p3 && !p01 && !(pf23 && pri12) && !(pf01 && !pri0) && (!p2 || multicolor);
        var sf0 = pf0 && !(p23 && pri0) && !(p01 && pri01) && !sf3;
        var sf1 = pf1 && !(p23 && pri0) && !(p01 && pri01) && !sf3;
        var sf2 = pf2 && !(p23 && pri03) && !(p01 && !pri2) && !sf3;
        var sb = !p01 && !p23 && !pf01 && !pf23;

        var color = 0;
        if (sp0) color |= _registers[0x12];
        if (sp1) color |= _registers[0x13];
        if (sp2) color |= _registers[0x14];
        if (sp3) color |= _registers[0x15];
        if (sf0) color |= _registers[0x16];
        if (sf1) color |= _registers[0x17];
        if (sf2) color |= highResolutionText && playfield != 0 ? playfieldColor : _registers[0x18];
        if (sf3) color |= _registers[0x19];
        if (sb) color |= _registers[0x1A];
        if (highResolutionText && playfield != 0)
            color = (color & 0xF0) | (playfieldColor & 0x0E);
        return (byte)color;
    }

    private byte GtiaSpecialColor(int mode, byte pixel) => mode switch
    {
        1 => (byte)(_registers[0x1A] | pixel),
        _ => pixel == 0 ? (byte)(_registers[0x1A] & 0xF0) : (byte)(_registers[0x1A] | (pixel << 4))
    };

    private void LoadTriggeredGraphics(int rasterX)
    {
        for (var player = 0; player < 4; player++)
        {
            if (rasterX != _registers[player] * 2) continue;
            _playerShiftRegisters[player] |= _players[player];
            _playerShiftStates[player] = 0;
        }

        for (var missile = 0; missile < 4; missile++)
        {
            if (rasterX != _registers[4 + missile] * 2) continue;
            _missileShiftRegisters[missile] |= _missiles[missile];
            _missileShiftStates[missile] = 0;
        }
    }

    private int CurrentPlayerMask()
    {
        var mask = 0;
        for (var player = 0; player < 4; player++)
            if ((_playerShiftRegisters[player] & 0x80) != 0) mask |= 1 << player;
        return mask;
    }

    private int CurrentMissileMask()
    {
        var mask = 0;
        for (var missile = 0; missile < 4; missile++)
            if ((_missileShiftRegisters[missile] & 0x02) != 0) mask |= 1 << missile;
        return mask;
    }

    private void AdvanceGraphicsShiftRegisters()
    {
        for (var player = 0; player < 4; player++)
        {
            var size = _registers[8 + player] & 3;
            _playerShiftStates[player] = (byte)((_playerShiftStates[player] + 1) & size);
            if (_playerShiftStates[player] == 0) _playerShiftRegisters[player] <<= 1;
        }

        for (var missile = 0; missile < 4; missile++)
        {
            var size = (_registers[0x0C] >> (missile * 2)) & 3;
            _missileShiftStates[missile] = (byte)((_missileShiftStates[missile] + 1) & size);
            if (_missileShiftStates[missile] == 0) _missileShiftRegisters[missile] <<= 1;
        }
    }

    private static byte DecodeMode10Pixel(ReadOnlySpan<byte> pixels, int x)
    {
        if (x < 0) return 0;
        var group = x & ~3;
        byte value = 0;
        for (var bit = 0; bit < 4; bit++)
        {
            var source = group + bit;
            if (source < pixels.Length && (pixels[source] & 0x02) != 0)
                value |= (byte)(0x08 >> bit);
        }
        return value;
    }

    private static byte DecodeLowResolutionSpecialPixel(ReadOnlySpan<byte> pixels, int x)
    {
        if (x < 0) return 0;
        var group = x & ~3;
        var first = group < pixels.Length ? LowResolutionPlayfieldEncoding(pixels[group]) : (byte)0;
        var second = group + 2 < pixels.Length ? LowResolutionPlayfieldEncoding(pixels[group + 2]) : (byte)0;
        return (byte)((first << 2) | second);
    }

    private static byte LowResolutionPlayfieldEncoding(byte playfield) => playfield switch
    {
        0 or 1 => 0, // Tło i PF0 mają ten sam kod AN0–1.
        2 => 1,
        3 => 2,
        4 => 3,
        _ => 0
    };

    public AtariGtiaStateSnapshot CaptureState() => new(
        (byte[])_registers.Clone(),
        (byte[])_collisions.Clone(),
        (byte[])_players.Clone(),
        (byte[])_missiles.Clone(),
        (bool[])_triggers.Clone(),
        (bool[])_latchedTriggers.Clone(),
        _consoleInput,
        _frameVersion);

    public void RestoreState(AtariGtiaStateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Array.Copy(state.Registers, _registers, Math.Min(state.Registers.Length, _registers.Length));
        Array.Copy(state.Collisions, _collisions, Math.Min(state.Collisions.Length, _collisions.Length));
        Array.Copy(state.Players, _players, Math.Min(state.Players.Length, _players.Length));
        Array.Copy(state.Missiles, _missiles, Math.Min(state.Missiles.Length, _missiles.Length));
        Array.Copy(state.Triggers, _triggers, Math.Min(state.Triggers.Length, _triggers.Length));
        Array.Copy(state.LatchedTriggers, _latchedTriggers, Math.Min(state.LatchedTriggers.Length, _latchedTriggers.Length));
        _consoleInput = state.ConsoleInput;
        _frameVersion = state.FrameVersion + 1;
    }
}

public sealed record AtariGtiaStateSnapshot(
    byte[] Registers,
    byte[] Collisions,
    byte[] Players,
    byte[] Missiles,
    bool[] Triggers,
    bool[] LatchedTriggers,
    byte ConsoleInput,
    long FrameVersion);
