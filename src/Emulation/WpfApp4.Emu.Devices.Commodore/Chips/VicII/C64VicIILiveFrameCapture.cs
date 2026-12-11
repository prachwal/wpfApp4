using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Captures completed raster frames from the scheduler's existing cycle stream.</summary>
/// <remarks>
/// It observes the cycle results (the line-state sample after cycle 16 and the final cycle of each line)
/// and never ticks the scheduler itself.
/// The first settled PAL frame is discarded by default, matching the offline renderer's warm-up.
/// </remarks>
public sealed class C64VicIILiveFrameCapture
{
    private readonly C64VicIIPalRasterScheduler _scheduler;
    private readonly C64VicIIRasterFrameComposer _compositor;
    private readonly int _warmupFrames;
    private int _completedFrames;

    /// <summary>Creates a capture attached to the same scheduler used by the machine runtime.</summary>
    /// <param name="pixelBufferRing">
    /// Number of reused pixel buffers (see <see cref="C64VicIIRasterFrameComposer"/>); a published frame stays intact
    /// until that many minus one further frames have been completed. Zero allocates every frame.
    /// </param>
    public C64VicIILiveFrameCapture(
        C64VicIIPalRasterScheduler scheduler,
        C64VicIIRegisters registers,
        C64VicIIBorderGeometry geometry,
        int warmupFrames = 1,
        int pixelBufferRing = 4)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(registers);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupFrames);
        _scheduler = scheduler;
        _compositor = new C64VicIIRasterFrameComposer(scheduler, registers, geometry, pixelBufferRing);
        _warmupFrames = warmupFrames;
        _compositor.BeginFrame();
    }

    /// <summary>The most recently completed settled frame, or null before the first publication.</summary>
    public C64VicIIFrame? LatestFrame { get; private set; }

    // perf-reviewed 2026-12-02: AggressiveInlining (commit 627c1f7, perf(c64)).
    /// <summary>Observes a completed machine cycle and composes its line if this was cycle 63.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Observe(C64VicIIPhaseResult result)
    {
        if (result.Plan.RasterCycle == C64VicIIRasterFrameComposer.LineStateCaptureCycle)
        {
            _compositor.CaptureLineState(result.Plan.RasterLine);
            return;
        }

        if (result.Plan.RasterCycle != _scheduler.Profile.CyclesPerLine)
            return;

        _compositor.ComposeLine(result.Plan.RasterLine);
        if (result.Plan.RasterLine != _scheduler.Profile.LinesPerFrame - 1)
            return;

        C64VicIIFrame frame = _compositor.CompleteFrame();
        _completedFrames++;
        if (_completedFrames > _warmupFrames)
            LatestFrame = frame;
        _compositor.BeginFrame();
    }

    /// <summary>Porzuca bieżącą klatkę i ostatnią gotową klatkę; pierwsza klatka po wywołaniu jest pomijana jak przy starcie.</summary>
    /// <remarks>Używane po przywróceniu stanu maszyny: kompozytor nie jest częścią snapshotu, więc niepełna klatka nie może trafić do hosta.</remarks>
    public void Restart()
    {
        _completedFrames = 0;
        LatestFrame = null;
        _compositor.BeginFrame();
    }
}
