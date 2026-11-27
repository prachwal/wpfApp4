using System.Diagnostics;
using System.Runtime.CompilerServices;
using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// Built-in test patterns for verifying pixel geometry (PAR), color format conversion, and frame throughput.
/// </summary>
public enum RasterTestPattern
{
    /// <summary>
    /// Animated plasma rendered directly into the BGRA32 write buffer (zero-copy path).
    /// </summary>
    PlasmaBgra32 = 0,

    /// <summary>
    /// Aspect calibration pattern with a PAR-compensated circle, pixel checkerboard, and SMPTE-like bars.
    /// When pixel geometry is configured accurately, the center circle appears perfectly round.
    /// </summary>
    AspectCalibrationGrid = 1,

    /// <summary>
    /// Animated 8-bit palette-indexed waves exercising the 256-entry LUT expansion path.
    /// </summary>
    PaletteCycleIndexed8 = 2,

    /// <summary>
    /// Animated 16-bit RGB565 gradient exercising the AVX2/SSE2 SIMD expansion path.
    /// </summary>
    Rgb565Gradient = 3
}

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
        long targetFrameTicks = Stopwatch.Frequency / 60;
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

            if (_benchmarkMode)
            {
                nextTick = Stopwatch.GetTimestamp();
                continue;
            }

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
