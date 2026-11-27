using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed class TripleBufferedRasterSurfaceTests
{
    [Fact]
    public unsafe void SubmitAndAcquire_PublishesLatestFrameAndTracksDroppedFrames()
    {
        TripleBufferedRasterSurface surface = new(new RasterDisplayConfig { Width = 8, Height = 4 });

        // Submit frame 1 (mailbox becomes dirty)
        Span<uint> buf1 = surface.AcquireWriteBuffer();
        buf1.Fill(0xFF112233u);
        surface.CommitWriteBuffer();

        // Submit frame 2 before consumer reads frame 1 -> frame 1 dropped
        Span<uint> buf2 = surface.AcquireWriteBuffer();
        buf2.Fill(0xFF445566u);
        surface.CommitWriteBuffer();

        Assert.Equal(2, surface.FrameVersion);
        Assert.Equal(2, surface.Metrics.SubmittedFrames);
        Assert.Equal(1, surface.Metrics.DroppedFrames);

        // Consumer acquires latest frame (frame 2)
        bool acquired = surface.TryAcquireReadFrame(forceRead: false, out uint* readPtr, out RasterDisplayConfig cfg, out int gen);
        Assert.True(acquired);
        Assert.Equal(8, cfg.Width);
        Assert.Equal(1, gen);
        Assert.Equal(0xFF445566u, readPtr[0]);
        Assert.Equal(0xFF445566u, readPtr[31]);

        // Second read without new submission returns false when forceRead == false
        bool secondAcquired = surface.TryAcquireReadFrame(forceRead: false, out _, out _, out _);
        Assert.False(secondAcquired);
    }

    [Fact]
    public unsafe void HotPathSubmission_AllocatesZeroManagedBytesPerFrame()
    {
        TripleBufferedRasterSurface surface = new(new RasterDisplayConfig { Width = 320, Height = 200 });
        byte[] indexedFrame = new byte[320 * 200];
        ushort[] rgb565Frame = new ushort[320 * 200];

        // Warm up JIT
        surface.AcquireWriteBuffer().Fill(0xFF00FF00u);
        surface.CommitWriteBuffer();
        surface.SubmitFrameIndexed8(indexedFrame, 320);
        surface.SubmitFrameRgb565(rgb565Frame, 320);
        surface.TryAcquireReadFrame(forceRead: false, out _, out _, out _);

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            Span<uint> write = surface.AcquireWriteBuffer();
            write[0] = (uint)i;
            surface.CommitWriteBuffer();
            surface.SubmitFrameIndexed8(indexedFrame, 320);
            surface.SubmitFrameRgb565(rgb565Frame, 320);
            surface.TryAcquireReadFrame(forceRead: false, out _, out _, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    [Fact]
    public unsafe void Configure_ResolutionChange_IncrementsGenerationAndReallocatesBuffers()
    {
        TripleBufferedRasterSurface surface = new(new RasterDisplayConfig { Width = 16, Height = 16 });
        Assert.Equal(256, surface.AcquireWriteBuffer().Length);

        RasterDisplayConfig? raisedConfig = null;
        surface.ConfigChanged += (_, c) => raisedConfig = c;

        RasterDisplayConfig next = new() { Width = 64, Height = 32, PixelAspectX = 5.0, PixelAspectY = 6.0 };
        surface.Configure(next);

        Assert.Equal(next, raisedConfig);
        Assert.Equal(2048, surface.AcquireWriteBuffer().Length);

        surface.TryAcquireReadFrame(forceRead: true, out _, out RasterDisplayConfig readCfg, out int generation);
        Assert.Equal(next, readCfg);
        Assert.Equal(2, generation);
    }

    [Fact]
    public async Task ConcurrentProducerAndConsumer_MaintainFrameIntegrityWithoutLocks()
    {
        TripleBufferedRasterSurface surface = new(new RasterDisplayConfig { Width = 64, Height = 64 });
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));

        const int totalFrames = 2000;
        int tornFrames = 0;
        int consumedFrames = 0;

        Task producer = Task.Run(() =>
        {
            for (int f = 1; f <= totalFrames; f++)
            {
                uint sentinel = 0xFF000000u | (uint)f;
                Span<uint> buf = surface.AcquireWriteBuffer();
                buf[0] = sentinel;
                buf[^1] = sentinel;
                surface.CommitWriteBuffer();
            }
        }, cts.Token);

        Task consumer = Task.Run(() =>
        {
            unsafe
            {
                while (true)
                {
                    bool producerDone = producer.IsCompleted;
                    if (surface.TryAcquireReadFrame(forceRead: false, out uint* ptr, out _, out _))
                    {
                        uint first = ptr[0];
                        uint last = ptr[64 * 64 - 1];
                        if (first != last)
                        {
                            Interlocked.Increment(ref tornFrames);
                        }

                        Interlocked.Increment(ref consumedFrames);
                    }
                    else if (producerDone)
                    {
                        break;
                    }
                }
            }
        }, cts.Token);

        await Task.WhenAll(producer, consumer);

        Assert.Equal(0, tornFrames);
        Assert.Equal(totalFrames, surface.FrameVersion);
        Assert.True(consumedFrames > 0);
    }

    [Fact]
    public async Task RapidPresetSwitchingDuringActivePlayback_DoesNotCrashGeneratorThread()
    {
        TripleBufferedRasterSurface surface = new(RasterDisplayPresets.NesNtsc.Config);
        using RasterTestPatternGenerator generator = new(surface)
        {
            Pattern = RasterTestPattern.PaletteCycleIndexed8,
            BenchmarkMode = true
        };

        generator.Start();

        try
        {
            RasterDisplayPreset[] cycle =
            [
                RasterDisplayPresets.NesNtsc,      // 256x240 Indexed8
                RasterDisplayPresets.C64Pal,       // 320x200 Indexed8 (previously crashed!)
                RasterDisplayPresets.GameBoy,      // 160x144 Rgb565
                RasterDisplayPresets.CgaHiRes,     // 640x200 Bgra32
                RasterDisplayPresets.VgaMode13h    // 320x200 Bgra32
            ];

            for (int i = 0; i < 40; i++)
            {
                RasterDisplayPreset preset = cycle[i % cycle.Length];
                generator.Pattern = preset.Config.PixelFormat switch
                {
                    RasterPixelFormat.Indexed8 => RasterTestPattern.PaletteCycleIndexed8,
                    RasterPixelFormat.Rgb565 => RasterTestPattern.Rgb565Gradient,
                    _ => RasterTestPattern.PlasmaBgra32
                };
                surface.Configure(preset.Config);
                await Task.Delay(3);
            }

            Assert.True(generator.IsRunning);
            Assert.True(surface.FrameVersion > 0);
        }
        finally
        {
            generator.Stop();
        }
    }
}
