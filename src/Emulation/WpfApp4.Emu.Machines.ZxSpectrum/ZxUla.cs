using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Serializable snapshot of ZX Spectrum ULA video, audio, and interrupt timing state.</summary>
public sealed record ZxUlaStateSnapshot(
    int BorderColor,
    bool MicOutput,
    bool SpeakerOutput,
    bool EarLevel,
    bool InterruptActive,
    long FrameTStates,
    int FrameCounter);

/// <summary>
/// ZX Spectrum ULA: single-pass BGRA32 renderer (352x296 with border and FLASH), 8x5 keyboard matrix, port $FE I/O, and 50 Hz INT timing.
/// </summary>
public sealed class ZxUla
{
    public const int FrameWidth = 352;
    public const int FrameHeight = 296;
    public const int ActiveWidth = 256;
    public const int ActiveHeight = 192;
    public const int ActiveLeft = 48;
    public const int ActiveTop = 52;
    public const int InterruptTStates = 32;

    public static readonly uint[] PaletteBgra =
    [
        0xFF000000, // 0: Black
        0xFF0000D7, // 1: Blue
        0xFFD70000, // 2: Red
        0xFFD700D7, // 3: Magenta
        0xFF00D700, // 4: Green
        0xFF00D7D7, // 5: Cyan
        0xFFD7D700, // 6: Yellow
        0xFFD7D7D7, // 7: White
        0xFF000000, // 8: Bright Black
        0xFF0000FF, // 9: Bright Blue
        0xFFFF0000, // 10: Bright Red
        0xFFFF00FF, // 11: Bright Magenta
        0xFF00FF00, // 12: Bright Green
        0xFF00FFFF, // 13: Bright Cyan
        0xFFFFFF00, // 14: Bright Yellow
        0xFFFFFFFF, // 15: Bright White
    ];

    private static readonly int[] BitmapRowOffsets = BuildBitmapRowOffsets();

    private readonly int _framePeriodTStates;
    private readonly byte[] _keyRows = new byte[8];
    private long _frameTStates;
    private int _frameCounter;

    public ZxUla(int frameTStates = 69_888)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frameTStates, InterruptTStates);
        _framePeriodTStates = frameTStates;
        Reset();
    }

    public int BorderColor { get; private set; }

    public bool MicOutput { get; private set; }

    public bool SpeakerOutput { get; private set; }

    public bool EarLevel { get; set; }

    public bool InterruptActive { get; private set; }

    public void SetKey(int row, int col, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, 8);
        ArgumentOutOfRangeException.ThrowIfNegative(col);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(col, 5);

        byte mask = (byte)(1 << col);
        if (pressed)
        {
            _keyRows[row] &= (byte)~mask;
        }
        else
        {
            _keyRows[row] |= mask;
        }
    }

    public void ClearKeys() => Array.Fill(_keyRows, (byte)0x1F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadPort(ushort port)
    {
        int high = port >> 8;
        int columns = 0x1F;
        for (int row = 0; row < 8; row++)
        {
            if ((high & (1 << row)) == 0)
            {
                columns &= _keyRows[row];
            }
        }

        return (byte)(0xA0 | columns | (EarLevel ? 0x40 : 0));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WritePort(byte value)
    {
        BorderColor = value & 0x07;
        MicOutput = (value & 0x08) != 0;
        SpeakerOutput = (value & 0x10) != 0;
    }

    public void Advance(long tStates, ReadOnlySpan<byte> screenBank, Span<uint> argb, out bool frameCompleted)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tStates);
        frameCompleted = false;
        _frameTStates += tStates;

        while (_frameTStates >= _framePeriodTStates)
        {
            _frameTStates -= _framePeriodTStates;
            _frameCounter++;
            RenderFrame(screenBank, argb);
            frameCompleted = true;
        }

        InterruptActive = _frameTStates < InterruptTStates;
    }

    public void RenderFrame(ReadOnlySpan<byte> screenBank, Span<uint> argb)
    {
        if (screenBank.Length < 0x1B00)
        {
            throw new ArgumentException("Screen bank span must be at least 6912 bytes.", nameof(screenBank));
        }

        const int totalPixels = FrameWidth * FrameHeight;
        if (argb.Length < totalPixels)
        {
            throw new ArgumentException($"Destination framebuffer must be at least {totalPixels} pixels.", nameof(argb));
        }

        ReadOnlySpan<byte> vram = screenBank[..0x1B00];
        Span<uint> dst = argb[..totalPixels];
        uint[] palette = PaletteBgra;
        uint border = palette[BorderColor & 0x07];
        bool flashInvert = (_frameCounter & 16) != 0;

        dst[..(ActiveTop * FrameWidth)].Fill(border);
        const int bottomStart = (ActiveTop + ActiveHeight) * FrameWidth;
        dst[bottomStart..].Fill(border);

        const int rightBorderWidth = FrameWidth - ActiveLeft - ActiveWidth;

        for (int y = 0; y < ActiveHeight; y++)
        {
            int dstRowStart = (ActiveTop + y) * FrameWidth;
            dst.Slice(dstRowStart, ActiveLeft).Fill(border);
            dst.Slice(dstRowStart + ActiveLeft + ActiveWidth, rightBorderWidth).Fill(border);

            int bitmapBase = BitmapRowOffsets[y];
            int attrBase = 0x1800 + ((y >> 3) << 5);
            int dstX = dstRowStart + ActiveLeft;

            for (int col = 0; col < 32; col++)
            {
                byte pixels = vram[bitmapBase + col];
                byte attr = vram[attrBase + col];
                int bright = (attr & 0x40) >> 3;
                uint ink = palette[(attr & 0x07) | bright];
                uint paper = palette[((attr >> 3) & 0x07) | bright];

                if ((attr & 0x80) != 0 && flashInvert)
                {
                    (ink, paper) = (paper, ink);
                }

                dst[dstX] = (pixels & 0x80) != 0 ? ink : paper;
                dst[dstX + 1] = (pixels & 0x40) != 0 ? ink : paper;
                dst[dstX + 2] = (pixels & 0x20) != 0 ? ink : paper;
                dst[dstX + 3] = (pixels & 0x10) != 0 ? ink : paper;
                dst[dstX + 4] = (pixels & 0x08) != 0 ? ink : paper;
                dst[dstX + 5] = (pixels & 0x04) != 0 ? ink : paper;
                dst[dstX + 6] = (pixels & 0x02) != 0 ? ink : paper;
                dst[dstX + 7] = (pixels & 0x01) != 0 ? ink : paper;
                dstX += 8;
            }
        }
    }

    public void SetBorderColor(int borderColor) => BorderColor = borderColor & 0x07;

    public ZxUlaStateSnapshot CaptureState() => new(
        BorderColor,
        MicOutput,
        SpeakerOutput,
        EarLevel,
        InterruptActive,
        _frameTStates,
        _frameCounter);

    public void RestoreState(ZxUlaStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ClearKeys();
        BorderColor = snapshot.BorderColor & 0x07;
        MicOutput = snapshot.MicOutput;
        SpeakerOutput = snapshot.SpeakerOutput;
        EarLevel = snapshot.EarLevel;
        InterruptActive = snapshot.InterruptActive;
        _frameTStates = Math.Clamp(snapshot.FrameTStates, 0, _framePeriodTStates - 1);
        _frameCounter = snapshot.FrameCounter;
    }

    public void Reset()
    {
        ClearKeys();
        BorderColor = 0;
        MicOutput = false;
        SpeakerOutput = false;
        EarLevel = false;
        InterruptActive = false;
        _frameTStates = 0;
        _frameCounter = 0;
    }

    private static int[] BuildBitmapRowOffsets()
    {
        int[] offsets = new int[ActiveHeight];
        for (int y = 0; y < ActiveHeight; y++)
        {
            offsets[y] = ((y & 0xC0) << 5) | ((y & 7) << 8) | ((y & 0x38) << 2);
        }

        return offsets;
    }
}
