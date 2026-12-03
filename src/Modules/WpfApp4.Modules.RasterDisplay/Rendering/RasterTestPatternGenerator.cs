using System.Diagnostics;
using System.Runtime.CompilerServices;
using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// High-performance background test frame generator and uncapped FPS benchmark driver.
/// Uses precomputed lookup tables and unsafe pointer loops to keep CPU overhead minimal.
/// </summary>
[SkipLocalsInit]
internal sealed unsafe class RasterTestPatternGenerator : IDisposable
{
    private static readonly byte[] SinLut = CreateSinLut();
    private static readonly uint[] PlasmaPalette = CreatePlasmaPalette();

    private readonly IRasterDisplaySurface _surface;
    private readonly object _sync = new();

    private CancellationTokenSource? _cts;
    private Thread? _workerThread;

    private byte[] _indexedScratch = [];
    private ushort[] _rgb565Scratch = [];

    private volatile int _pattern = (int)RasterTestPattern.AspectCalibrationGrid;
    private volatile bool _benchmarkMode;
    private volatile int _refreshMode = (int)RasterRefreshMode.Paced;
    private volatile int _frameRateLimit = 60;
    private volatile int _delayFrames = 30;

    // Scrolling bars: one bar colour per column (rebuilt when the width changes), and the delay line of whole frames.
    private uint[] _barColumns = [];
    private uint[][] _delayRing = [];
    private int _delayRingPixels;
    private int _frameCounter;
    private bool _disposed;

    public RasterTestPatternGenerator(IRasterDisplaySurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _surface = surface;
    }

    public RasterTestPattern Pattern
    {
        get => (RasterTestPattern)_pattern;
        set => _pattern = (int)value;
    }

    public bool BenchmarkMode
    {
        get => _benchmarkMode;
        set => _benchmarkMode = value;
    }

    public RasterRefreshMode RefreshMode
    {
        get => (RasterRefreshMode)_refreshMode;
        set => _refreshMode = (int)value;
    }

    /// <summary>Frames per second when paced (see <see cref="RasterRefreshMode.Paced"/>).</summary>
    public int FrameRateLimit
    {
        get => _frameRateLimit;
        set => _frameRateLimit = Math.Clamp(value, 1, IRasterDisplayController.MaxFrameRateLimit);
    }

    /// <summary>Frames of delay for <see cref="RasterTestPattern.DelayedScene"/>.</summary>
    public int DelayFrames
    {
        get => _delayFrames;
        set => _delayFrames = Math.Clamp(value, 1, IRasterDisplayController.MaxDelayFrames);
    }

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _workerThread is { IsAlive: true };
            }
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_workerThread is { IsAlive: true })
            {
                return;
            }

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            _workerThread = new Thread(() => RunLoop(token))
            {
                IsBackground = true,
                Name = "RasterDisplay.TestPatternProducer",
                Priority = ThreadPriority.AboveNormal
            };
            _workerThread.Start();
        }
    }

    public void Stop()
    {
        Thread? threadToJoin;
        CancellationTokenSource? ctsToDispose;

        lock (_sync)
        {
            ctsToDispose = _cts;
            threadToJoin = _workerThread;
            _cts = null;
            _workerThread = null;
        }

        if (ctsToDispose is not null)
        {
            ctsToDispose.Cancel();
            threadToJoin?.Join(millisecondsTimeout: 1000);
            ctsToDispose.Dispose();
        }
    }

    public void RenderSingleFrame()
    {
        int frame = Interlocked.Increment(ref _frameCounter);
        try
        {
            RenderFrameInternal(frame, (RasterTestPattern)_pattern);
        }
        catch (ArgumentException)
        {
            // Ignore stale frame if resolution changed concurrently.
        }
    }

    private void RunLoop(CancellationToken token)
    {
        long nextTick = Stopwatch.GetTimestamp();

        while (!token.IsCancellationRequested)
        {
            int frame = Interlocked.Increment(ref _frameCounter);
            try
            {
                RenderFrameInternal(frame, (RasterTestPattern)_pattern);
            }
            catch (ArgumentException)
            {
                // Resolution changed concurrently on the UI thread between reading Config and submitting.
                // Safely skip this stale frame and re-sync on the next iteration.
            }

            // Unpaced (benchmark switch or RefreshMode.Unlimited): no sleep. Paced: the frame period comes from the limit.
            if (_benchmarkMode || (RasterRefreshMode)_refreshMode == RasterRefreshMode.Unlimited)
            {
                nextTick = Stopwatch.GetTimestamp();
                continue;
            }

            long targetFrameTicks = Stopwatch.Frequency / _frameRateLimit;
            nextTick += targetFrameTicks;
            long now = Stopwatch.GetTimestamp();
            long remaining = nextTick - now;

            if (remaining > 0)
            {
                int sleepMs = (int)((remaining * 1000) / Stopwatch.Frequency) - 1;
                if (sleepMs > 0)
                {
                    Thread.Sleep(sleepMs);
                }

                while (Stopwatch.GetTimestamp() < nextTick && !token.IsCancellationRequested)
                {
                    Thread.SpinWait(32);
                }
            }
            else if (remaining < -targetFrameTicks * 4)
            {
                nextTick = now;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderFrameInternal(int frame, RasterTestPattern pattern)
    {
        RasterDisplayConfig config = _surface.Config;
        int w = config.Width;
        int h = config.Height;

        switch (pattern)
        {
            case RasterTestPattern.PlasmaBgra32:
                RenderPlasmaBgra32(w, h, frame);
                break;

            case RasterTestPattern.AspectCalibrationGrid:
                RenderCalibrationGridBgra32(config, frame);
                break;

            case RasterTestPattern.PaletteCycleIndexed8:
                RenderIndexed8Wave(w, h, frame);
                break;

            case RasterTestPattern.Rgb565Gradient:
                RenderRgb565Gradient(w, h, frame);
                break;

            case RasterTestPattern.ScrollingBars:
                RenderScrollingBars(w, h, frame);
                break;

            case RasterTestPattern.DelayedScene:
                RenderDelayedScene(w, h, frame);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderPlasmaBgra32(int width, int height, int frame)
    {
        Span<uint> buffer = _surface.AcquireWriteBuffer();
        if (buffer.Length < width * height)
        {
            return;
        }

        int t1 = frame << 1;
        int t2 = frame * 3;

        fixed (uint* dst = buffer)
        fixed (byte* sin = SinLut)
        fixed (uint* pal = PlasmaPalette)
        {
            for (int y = 0; y < height; y++)
            {
                uint* row = dst + (nint)y * width;
                byte sy = sin[(y * 2 + t1) & 0xFF];
                int yt = (y + t2) & 0xFF;

                for (int x = 0; x < width; x++)
                {
                    int idx = (sin[(x * 2 + t1) & 0xFF] + sy + sin[(x + yt) & 0xFF]) & 0xFF;
                    row[x] = pal[idx];
                }
            }
        }

        _surface.CommitWriteBuffer();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderCalibrationGridBgra32(RasterDisplayConfig config, int frame)
    {
        int width = config.Width;
        int height = config.Height;
        Span<uint> buffer = _surface.AcquireWriteBuffer();
        if (buffer.Length < width * height)
        {
            return;
        }

        double cx = width * 0.5;
        double cy = height * 0.5;
        double parX = config.PixelAspectX;
        double parY = config.PixelAspectY;
        double radius = Math.Min(width * parX, height * parY) * 0.36;
        double rInnerSq = (radius - Math.Max(parX, parY) * 1.5) * (radius - Math.Max(parX, parY) * 1.5);
        double rOuterSq = (radius + Math.Max(parX, parY) * 1.5) * (radius + Math.Max(parX, parY) * 1.5);

        int barHeight = Math.Max(8, height / 8);
        int pulseX = (frame * 2) % Math.Max(1, width);

        ReadOnlySpan<uint> bars =
        [
            0xFFEBEBEBu, 0xFFEBEB10u, 0xFF10EBEBu, 0xFF10EB10u,
            0xFFEB10EBu, 0xFFEB1010u, 0xFF1010EBu, 0xFF181818u
        ];

        fixed (uint* dst = buffer)
        {
            for (int y = 0; y < height; y++)
            {
                uint* row = dst + (nint)y * width;
                bool isBorderY = y == 0 || y == height - 1;
                bool isGridY = (y & 15) == 0;
                double dy = (y - cy) * parY;
                double dySq = dy * dy;

                for (int x = 0; x < width; x++)
                {
                    if (isBorderY || x == 0 || x == width - 1)
                    {
                        row[x] = 0xFFFF3B30u; // Red outer frame border (checks overscan/crop)
                        continue;
                    }

                    if (y < barHeight)
                    {
                        int barIdx = (x * bars.Length) / width;
                        row[x] = bars[barIdx];
                        continue;
                    }

                    double dx = (x - cx) * parX;
                    double distSq = dx * dx + dySq;
                    if (distSq >= rInnerSq && distSq <= rOuterSq)
                    {
                        row[x] = 0xFFFFFFFFu; // PAR-compensated circle (should look perfectly round!)
                        continue;
                    }

                    if (x == pulseX)
                    {
                        row[x] = 0xFF00FF88u; // Moving vertical sync bar (detects tearing/judder)
                        continue;
                    }

                    if (isGridY || (x & 15) == 0)
                    {
                        row[x] = 0xFF3A3F4Bu;
                    }
                    else
                    {
                        row[x] = (((x ^ y) & 1) == 0) ? 0xFF161920u : 0xFF1D212Bu;
                    }
                }
            }
        }

        _surface.CommitWriteBuffer();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderIndexed8Wave(int width, int height, int frame)
    {
        int count = width * height;
        if (_indexedScratch.Length < count)
        {
            _indexedScratch = GC.AllocateUninitializedArray<byte>(count);
        }

        int shift = frame * 2;
        fixed (byte* dst = _indexedScratch)
        fixed (byte* sin = SinLut)
        {
            for (int y = 0; y < height; y++)
            {
                byte* row = dst + (nint)y * width;
                byte sy = sin[(y * 3 + shift) & 0xFF];
                for (int x = 0; x < width; x++)
                {
                    int idx = 16 + ((x + sy + shift) % 240);
                    row[x] = (byte)idx;
                }
            }
        }

        RasterDisplayConfig current = _surface.Config;
        if (current.Width != width || current.Height != height)
        {
            return;
        }

        _surface.SubmitFrameIndexed8(_indexedScratch.AsSpan(0, count), width);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderRgb565Gradient(int width, int height, int frame)
    {
        int count = width * height;
        if (_rgb565Scratch.Length < count)
        {
            _rgb565Scratch = GC.AllocateUninitializedArray<ushort>(count);
        }

        int phase = frame & 0x3F;
        fixed (ushort* dst = _rgb565Scratch)
        {
            for (int y = 0; y < height; y++)
            {
                ushort* row = dst + (nint)y * width;
                int g6 = ((y * 63) / Math.Max(1, height - 1)) & 0x3F;
                int gPart = g6 << 5;
                int b5 = ((y + phase) >> 1) & 0x1F;

                for (int x = 0; x < width; x++)
                {
                    int r5 = (((x * 31) / Math.Max(1, width - 1)) + (phase >> 1)) & 0x1F;
                    row[x] = (ushort)((r5 << 11) | gPart | b5);
                }
            }
        }

        RasterDisplayConfig current = _surface.Config;
        if (current.Width != width || current.Height != height)
        {
            return;
        }

        _surface.SubmitFrameRgb565(_rgb565Scratch.AsSpan(0, count), width);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    // perf-reviewed 2026-12-03: no allocation per frame. The bar column table is rebuilt only when the width changes; a row
    // is two span copies from that table. The delay line is allocated only when its size or length changes.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderScrollingBars(int width, int height, int frame)
    {
        Span<uint> buffer = _surface.AcquireWriteBuffer();
        if (buffer.Length < width * height)
        {
            return;
        }

        FillScrollingBars(buffer, width, height, frame);
        _surface.CommitWriteBuffer();
    }

    // The delayed scene shows what was written DelayFrames frames ago; the live scene is written into the same slot.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void RenderDelayedScene(int width, int height, int frame)
    {
        int count = width * height;
        Span<uint> buffer = _surface.AcquireWriteBuffer();
        if (buffer.Length < count)
        {
            return;
        }

        uint[] slot = SelectDelaySlot(count, frame);
        slot.AsSpan(0, count).CopyTo(buffer);
        FillScrollingBars(slot.AsSpan(0, count), width, height, frame);
        _surface.CommitWriteBuffer();
    }

    private uint[] SelectDelaySlot(int count, int frame)
    {
        int delay = _delayFrames;
        if (_delayRing.Length != delay || _delayRingPixels != count)
        {
            _delayRing = new uint[delay][];
            for (int i = 0; i < delay; i++)
            {
                uint[] slot = GC.AllocateUninitializedArray<uint>(count);
                slot.AsSpan().Fill(0xFF000000u); // black until the first frames have been written
                _delayRing[i] = slot;
            }

            _delayRingPixels = count;
        }

        return _delayRing[frame % delay];
    }

    private void FillScrollingBars(Span<uint> target, int width, int height, int frame)
    {
        if (_barColumns.Length != width)
        {
            _barColumns = BuildBarColumns(width);
        }

        // Colour bars move left by two pixels a frame; the grey band at the bottom stays still as a reference.
        int offset = (frame * 2) % width;
        int barRows = height - Math.Max(1, height / 8);
        for (int y = 0; y < height; y++)
        {
            Span<uint> row = target.Slice(y * width, width);
            if (y >= barRows)
            {
                row.Fill(0xFF3A3F4Bu);
                continue;
            }

            _barColumns.AsSpan(offset).CopyTo(row);
            _barColumns.AsSpan(0, offset).CopyTo(row[(width - offset)..]);
        }
    }

    private static uint[] BuildBarColumns(int width)
    {
        ReadOnlySpan<uint> colors =
        [
            0xFFEBEBEBu, 0xFFEBEB10u, 0xFF10EBEBu, 0xFF10EB10u,
            0xFFEB10EBu, 0xFFEB1010u, 0xFF1010EBu, 0xFF181818u
        ];

        uint[] columns = GC.AllocateUninitializedArray<uint>(width);
        for (int x = 0; x < width; x++)
        {
            columns[x] = colors[(int)((long)x * colors.Length / width)];
        }

        return columns;
    }

    private static byte[] CreateSinLut()
    {
        byte[] lut = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            lut[i] = (byte)((Math.Sin(i * (2.0 * Math.PI / 256.0)) + 1.0) * 127.5);
        }

        return lut;
    }

    private static uint[] CreatePlasmaPalette()
    {
        uint[] pal = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            double angle = i * (2.0 * Math.PI / 256.0);
            byte r = (byte)((Math.Sin(angle) + 1.0) * 127.5);
            byte g = (byte)((Math.Sin(angle + 2.0943951023931953) + 1.0) * 127.5);
            byte b = (byte)((Math.Sin(angle + 4.1887902047863905) + 1.0) * 127.5);
            pal[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        return pal;
    }
}
