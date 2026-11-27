using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// Wait-free, lock-free triple-buffered raster display surface backed by GC-pinned memory.
/// Producer threads submit frames with zero heap allocations and zero lock contention;
/// the WPF presentation thread atomically swaps the latest ready frame for VSync blitting.
/// </summary>
[SkipLocalsInit]
internal sealed unsafe class TripleBufferedRasterSurface : IRasterDisplaySurface
{
    private const int SlotMask = 0b11;
    private const int DirtyBit = 0b100;
    private const int PaletteSize = 256;

    /// <summary>
    /// Self-contained pinned triple-buffer set for a specific framebuffer resolution.
    /// Swapped atomically on resolution change so producer/consumer hot paths remain completely lock-free.
    /// </summary>
    internal sealed class SurfaceBufferSet
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int PixelCount;
        public readonly int Generation;

        // Pinned arrays stay alive for the lifetime of this set; raw pointers never relocate.
        private readonly uint[] _slot0;
        private readonly uint[] _slot1;
        private readonly uint[] _slot2;

        private readonly nint _ptr0;
        private readonly nint _ptr1;
        private readonly nint _ptr2;

        // Wait-free SPSC triple-buffer mailbox: bits 0..1 = slot index (0..2), bit 2 = dirty flag.
        internal int _mailbox;
        private int _writeSlot;
        private int _readSlot;

        public SurfaceBufferSet(int width, int height, int generation)
        {
            Width = width;
            Height = height;
            PixelCount = width * height;
            Generation = generation;

            _slot0 = GC.AllocateUninitializedArray<uint>(PixelCount, pinned: true);
            _slot1 = GC.AllocateUninitializedArray<uint>(PixelCount, pinned: true);
            _slot2 = GC.AllocateUninitializedArray<uint>(PixelCount, pinned: true);

            _slot0.AsSpan().Clear();
            _slot1.AsSpan().Clear();
            _slot2.AsSpan().Clear();

            _ptr0 = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_slot0));
            _ptr1 = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_slot1));
            _ptr2 = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_slot2));

            _writeSlot = 0;
            _mailbox = 1; // clean
            _readSlot = 2;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint[] GetSlotArray(int slot) => slot switch
        {
            0 => _slot0,
            1 => _slot1,
            _ => _slot2
        };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint* GetSlotPointer(int slot) => (uint*)(slot switch
        {
            0 => _ptr0,
            1 => _ptr1,
            _ => _ptr2
        });

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<uint> GetWriteSpan() => GetSlotArray(_writeSlot);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint* GetWritePointer() => GetSlotPointer(_writeSlot);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint* GetReadPointer() => GetSlotPointer(_readSlot);

        /// <summary>
        /// Atomically publishes the current write slot to the mailbox.
        /// Returns true if an unread frame was overwritten (dropped).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool PublishWriteSlot()
        {
            int previous = Interlocked.Exchange(ref _mailbox, _writeSlot | DirtyBit);
            _writeSlot = previous & SlotMask;
            return (previous & DirtyBit) != 0;
        }

        /// <summary>
        /// Atomically swaps the consumer read slot with the mailbox if a newer frame is ready.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryAcquireNewReadSlot()
        {
            int current = Volatile.Read(ref _mailbox);
            if ((current & DirtyBit) == 0)
            {
                return false;
            }

            int previous = Interlocked.Exchange(ref _mailbox, _readSlot);
            _readSlot = previous & SlotMask;
            return true;
        }
    }

    private readonly object _configLock = new();
    private readonly uint[] _palette;
    private readonly nint _palettePtr;

    private RasterDisplayConfig _config;
    private SurfaceBufferSet _bufferSet;
    private SurfaceBufferSet? _acquiredWriteSet;
    private int _generation;

    // Lock-free telemetry counters
    private long _frameVersion;
    private long _submittedFrames;
    private long _presentedFrames;
    private long _droppedFrames;
    private long _lastBlitTicks;
    private long _lastPresentTicks;
    private long _smoothedFrameTicks;

    // Rolling 1-second FPS window
    private long _windowStartTimestamp;
    private long _windowStartSubmitted;
    private long _windowStartPresented;
    private double _presentedFps;
    private double _submittedFps;

    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
    private static readonly double TicksToUs = 1_000_000.0 / Stopwatch.Frequency;

    public TripleBufferedRasterSurface()
        : this(RasterDisplayPresets.VgaMode13h.Config)
    {
    }

    public TripleBufferedRasterSurface(RasterDisplayConfig initialConfig)
    {
        ArgumentNullException.ThrowIfNull(initialConfig);
        initialConfig.Validate();

        _palette = GC.AllocateUninitializedArray<uint>(PaletteSize, pinned: true);
        _palettePtr = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_palette));
        InitializeDefaultPalette(_palette);

        _config = initialConfig;
        _generation = 1;
        _bufferSet = new SurfaceBufferSet(initialConfig.Width, initialConfig.Height, _generation);
        _windowStartTimestamp = Stopwatch.GetTimestamp();
    }

    public RasterDisplayConfig Config => Volatile.Read(ref _config);

    public long FrameVersion => Volatile.Read(ref _frameVersion);

    public RasterDisplayMetrics Metrics
    {
        get
        {
            UpdateFpsWindowIfDue();
            long submitted = Volatile.Read(ref _submittedFrames);
            long presented = Volatile.Read(ref _presentedFrames);
            long dropped = Volatile.Read(ref _droppedFrames);
            double frameTimeMs = Volatile.Read(ref _smoothedFrameTicks) * TicksToMs;
            double blitTimeUs = Volatile.Read(ref _lastBlitTicks) * TicksToUs;

            return new RasterDisplayMetrics(
                Volatile.Read(ref _presentedFps),
                Volatile.Read(ref _submittedFps),
                frameTimeMs,
                blitTimeUs,
                submitted,
                presented,
                dropped);
        }
    }

    public event EventHandler<RasterDisplayConfig>? ConfigChanged;

    public void Configure(RasterDisplayConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        lock (_configLock)
        {
            RasterDisplayConfig previous = _config;
            if (previous == config)
            {
                return;
            }

            bool resolutionChanged = previous.Width != config.Width || previous.Height != config.Height;
            _config = config;

            if (resolutionChanged)
            {
                int nextGen = Interlocked.Increment(ref _generation);
                SurfaceBufferSet nextSet = new(config.Width, config.Height, nextGen);
                Volatile.Write(ref _bufferSet, nextSet);
            }
        }

        ConfigChanged?.Invoke(this, config);
    }

    public void SetPalette(ReadOnlySpan<uint> bgra32Palette)
    {
        int count = Math.Min(bgra32Palette.Length, PaletteSize);
        if (count == 0)
        {
            return;
        }

        bgra32Palette[..count].CopyTo(_palette);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<uint> AcquireWriteBuffer()
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        Volatile.Write(ref _acquiredWriteSet, set);
        return set.GetWriteSpan();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CommitWriteBuffer()
    {
        SurfaceBufferSet? acquired = Volatile.Read(ref _acquiredWriteSet);
        SurfaceBufferSet current = Volatile.Read(ref _bufferSet);
        if (acquired is not null && !ReferenceEquals(acquired, current))
        {
            // Resolution changed mid-frame; discard stale write instead of publishing uninitialized pixels.
            Interlocked.Increment(ref _droppedFrames);
            return;
        }

        PublishCore(current);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SubmitFrameBgra32(ReadOnlySpan<uint> pixels)
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        if (pixels.Length < set.PixelCount)
        {
            throw new ArgumentException($"Expected at least {set.PixelCount} BGRA32 pixels, received {pixels.Length}.", nameof(pixels));
        }

        fixed (uint* srcPtr = pixels)
        {
            nuint bytes = (nuint)(uint)set.PixelCount * sizeof(uint);
            Buffer.MemoryCopy(srcPtr, set.GetWritePointer(), bytes, bytes);
        }

        PublishCore(set);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SubmitFrameBgra32(ReadOnlySpan<byte> bytes, int sourceStrideBytes)
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        int minRowBytes = set.Width * sizeof(uint);
        if (sourceStrideBytes < minRowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceStrideBytes), sourceStrideBytes, $"Stride must be at least {minRowBytes} bytes.");
        }

        int requiredBytes = (set.Height - 1) * sourceStrideBytes + minRowBytes;
        if (bytes.Length < requiredBytes)
        {
            throw new ArgumentException($"Expected at least {requiredBytes} bytes, received {bytes.Length}.", nameof(bytes));
        }

        fixed (byte* srcPtr = bytes)
        {
            PixelBlitter.CopyBgra32(srcPtr, set.GetWritePointer(), set.Width, set.Height, sourceStrideBytes, set.Width);
        }

        PublishCore(set);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SubmitFrameIndexed8(ReadOnlySpan<byte> indices, int sourceStrideBytes)
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        if (sourceStrideBytes < set.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceStrideBytes), sourceStrideBytes, $"Stride must be at least {set.Width} bytes.");
        }

        int requiredBytes = (set.Height - 1) * sourceStrideBytes + set.Width;
        if (indices.Length < requiredBytes)
        {
            throw new ArgumentException($"Expected at least {requiredBytes} bytes, received {indices.Length}.", nameof(indices));
        }

        fixed (byte* srcPtr = indices)
        {
            PixelBlitter.ConvertIndexed8ToBgra32(
                srcPtr,
                set.GetWritePointer(),
                (uint*)_palettePtr,
                set.Width,
                set.Height,
                sourceStrideBytes,
                set.Width);
        }

        PublishCore(set);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SubmitFrameRgb565(ReadOnlySpan<ushort> pixels, int sourceStridePixels)
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        if (sourceStridePixels < set.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceStridePixels), sourceStridePixels, $"Stride must be at least {set.Width} pixels.");
        }

        int requiredPixels = (set.Height - 1) * sourceStridePixels + set.Width;
        if (pixels.Length < requiredPixels)
        {
            throw new ArgumentException($"Expected at least {requiredPixels} pixels, received {pixels.Length}.", nameof(pixels));
        }

        fixed (ushort* srcPtr = pixels)
        {
            PixelBlitter.ConvertRgb565ToBgra32(
                srcPtr,
                set.GetWritePointer(),
                set.Width,
                set.Height,
                sourceStridePixels,
                set.Width);
        }

        PublishCore(set);
    }

    /// <summary>
    /// Consumer-side lock-free frame acquisition. Called on the WPF presentation thread.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryAcquireReadFrame(
        bool forceRead,
        out uint* pixels,
        out RasterDisplayConfig config,
        out int generation)
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        config = Volatile.Read(ref _config);
        generation = set.Generation;

        bool hasNewFrame = set.TryAcquireNewReadSlot();
        if (!hasNewFrame && !forceRead)
        {
            pixels = null;
            return false;
        }

        pixels = set.GetReadPointer();
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RecordPresentation(long blitElapsedTicks)
    {
        long now = Stopwatch.GetTimestamp();
        long prev = Interlocked.Exchange(ref _lastPresentTicks, now);
        if (prev != 0)
        {
            long delta = now - prev;
            long prevSmoothed = Volatile.Read(ref _smoothedFrameTicks);
            long smoothed = prevSmoothed == 0 ? delta : (prevSmoothed * 7 + delta) >> 3;
            Volatile.Write(ref _smoothedFrameTicks, smoothed);
        }

        Volatile.Write(ref _lastBlitTicks, blitElapsedTicks);
        Interlocked.Increment(ref _presentedFrames);
    }

    public bool TryCopyCurrentFrameBgra32(Span<uint> destination, out RasterDisplayConfig config)
    {
        SurfaceBufferSet set = Volatile.Read(ref _bufferSet);
        config = Volatile.Read(ref _config);

        if (destination.Length < set.PixelCount)
        {
            return false;
        }

        // Read the most recently published slot (mailbox if dirty, otherwise current read slot)
        int mailboxState = Volatile.Read(ref _bufferSet._mailbox);
        uint* srcPtr = (mailboxState & DirtyBit) != 0
            ? set.GetSlotPointer(mailboxState & SlotMask)
            : set.GetReadPointer();

        fixed (uint* dstPtr = destination)
        {
            nuint bytes = (nuint)(uint)set.PixelCount * sizeof(uint);
            Buffer.MemoryCopy(srcPtr, dstPtr, bytes, bytes);
        }

        return true;
    }

    public void ResetMetrics()
    {
        Interlocked.Exchange(ref _submittedFrames, 0);
        Interlocked.Exchange(ref _presentedFrames, 0);
        Interlocked.Exchange(ref _droppedFrames, 0);
        Volatile.Write(ref _lastBlitTicks, 0);
        Volatile.Write(ref _lastPresentTicks, 0);
        Volatile.Write(ref _smoothedFrameTicks, 0);
        Volatile.Write(ref _presentedFps, 0.0);
        Volatile.Write(ref _submittedFps, 0.0);
        Volatile.Write(ref _windowStartTimestamp, Stopwatch.GetTimestamp());
        Volatile.Write(ref _windowStartSubmitted, 0);
        Volatile.Write(ref _windowStartPresented, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void PublishCore(SurfaceBufferSet set)
    {
        bool dropped = set.PublishWriteSlot();
        Interlocked.Increment(ref _submittedFrames);
        Interlocked.Increment(ref _frameVersion);
        if (dropped)
        {
            Interlocked.Increment(ref _droppedFrames);
        }
    }

    private void UpdateFpsWindowIfDue()
    {
        long now = Stopwatch.GetTimestamp();
        long start = Volatile.Read(ref _windowStartTimestamp);
        long elapsed = now - start;
        if (elapsed < Stopwatch.Frequency / 4) // 250ms rolling window
        {
            return;
        }

        double seconds = (double)elapsed / Stopwatch.Frequency;
        long submitted = Volatile.Read(ref _submittedFrames);
        long presented = Volatile.Read(ref _presentedFrames);

        long prevSubmitted = Volatile.Read(ref _windowStartSubmitted);
        long prevPresented = Volatile.Read(ref _windowStartPresented);

        Volatile.Write(ref _submittedFps, Math.Max(0.0, (submitted - prevSubmitted) / seconds));
        Volatile.Write(ref _presentedFps, Math.Max(0.0, (presented - prevPresented) / seconds));
        Volatile.Write(ref _windowStartTimestamp, now);
        Volatile.Write(ref _windowStartSubmitted, submitted);
        Volatile.Write(ref _windowStartPresented, presented);
    }

    private static void InitializeDefaultPalette(uint[] palette)
    {
        // Classic 16 EGA/C64-inspired colors + smooth 240-color HSV rainbow ramp
        ReadOnlySpan<uint> base16 =
        [
            0xFF000000u, 0xFF0000AAu, 0xFF00AA00u, 0xFF00AAAAu,
            0xFFAA0000u, 0xFFAA00AAu, 0xFFAA5500u, 0xFFAAAAAAu,
            0xFF555555u, 0xFF5555FFu, 0xFF55FF55u, 0xFF55FFFFu,
            0xFFFF5555u, 0xFFFF55FFu, 0xFFFFFF55u, 0xFFFFFFFFu
        ];

        base16.CopyTo(palette);

        for (int i = 16; i < PaletteSize; i++)
        {
            double hue = (i - 16) / 240.0 * 6.0;
            int sector = (int)hue;
            double frac = hue - sector;
            byte rising = (byte)(frac * 255.0);
            byte falling = (byte)((1.0 - frac) * 255.0);

            (byte r, byte g, byte b) = sector switch
            {
                0 => ((byte)255, rising, (byte)0),
                1 => (falling, (byte)255, (byte)0),
                2 => ((byte)0, (byte)255, rising),
                3 => ((byte)0, falling, (byte)255),
                4 => (rising, (byte)0, (byte)255),
                _ => ((byte)255, (byte)0, falling)
            };

            palette[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }
    }
}
