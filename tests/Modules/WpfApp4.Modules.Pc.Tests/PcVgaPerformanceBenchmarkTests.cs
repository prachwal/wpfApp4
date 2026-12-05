using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.RasterDisplay.Glyphs;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>
/// Measurements of the VGA picture path of the 386 profile (renderer cost, lock contention between StepFrame and TryRender, host timer
/// granularity, row mapping of 480/350-line modes into the 400-line frame). They only print numbers and run when WPFAPP4_PERF=1 is set,
/// so a normal test run is not slowed. Run in Release:
/// <c>$env:WPFAPP4_PERF=1; dotnet test tests/Modules/WpfApp4.Modules.Pc.Tests -c Release --filter FullyQualifiedName~PcVgaPerformanceBenchmarkTests --logger "console;verbosity=detailed"</c>
/// </summary>
public sealed class PcVgaPerformanceBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int Width = PcEmulatorSession.ScreenWidth;
    private const int Height = PcEmulatorSession.ScreenHeight;
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-vga-perf").FullName;

    private static bool Enabled => Environment.GetEnvironmentVariable("WPFAPP4_PERF") == "1";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // ---- VGA register set-up (values of the IBM VGA BIOS parameter table for the mode) ----

    private static void Seq(VgaAdapter vga, byte index, byte value) { vga.Out(0x3C4, index); vga.Out(0x3C5, value); }

    private static void Gc(VgaAdapter vga, byte index, byte value) { vga.Out(0x3CE, index); vga.Out(0x3CF, value); }

    private static void Crtc(VgaAdapter vga, byte index, byte value) { vga.Out(0x3D4, index); vga.Out(0x3D5, value); }

    private static void Attr(VgaAdapter vga, byte index, byte value) { _ = vga.In(0x3DA); vga.Out(0x3C0, (byte)(index | 0x20)); vga.Out(0x3C0, value); }

    public enum Mode { Text03, Vga13, Vga12, Vga10 }

    internal static void SetMode(VgaAdapter vga, Mode mode)
    {
        if (mode == Mode.Text03)
        {
            for (uint i = 0; i < 80 * 25; i++)
            {
                vga.WriteMemory(0xB8000 + (i * 2), (byte)('A' + (i % 26)));
                vga.WriteMemory(0xB8000 + (i * 2) + 1, (byte)(i & 0x7F));
            }

            return;
        }

        Crtc(vga, 0x11, 0x00); // unlock 0-7
        Seq(vga, 2, 0x0F);
        Crtc(vga, 0x01, 0x4F);
        Crtc(vga, 0x13, 0x28);
        Crtc(vga, 0x18, 0xFF);
        switch (mode)
        {
            case Mode.Vga13:
                Seq(vga, 4, 0x0E);
                Gc(vga, 5, 0x40);
                Gc(vga, 6, 0x05);
                Attr(vga, 0x10, 0x41);
                Crtc(vga, 0x07, 0x1F);
                Crtc(vga, 0x09, 0x41);
                Crtc(vga, 0x12, 0x8F);
                Crtc(vga, 0x14, 0x40);
                Crtc(vga, 0x17, 0xA3);
                break;
            case Mode.Vga12:
                Seq(vga, 4, 0x06);
                Gc(vga, 5, 0x00);
                Gc(vga, 6, 0x05);
                Attr(vga, 0x10, 0x01);
                Crtc(vga, 0x07, 0x3E);
                Crtc(vga, 0x09, 0x40);
                Crtc(vga, 0x12, 0xDF);
                Crtc(vga, 0x17, 0xE3);
                break;
            case Mode.Vga10:
                Seq(vga, 4, 0x06);
                Gc(vga, 5, 0x00);
                Gc(vga, 6, 0x05);
                Attr(vga, 0x10, 0x01);
                Crtc(vga, 0x07, 0x1F);
                Crtc(vga, 0x09, 0x40);
                Crtc(vga, 0x12, 0x5D);
                Crtc(vga, 0x17, 0xE3);
                break;
        }

        Random random = new(1);
        for (int plane = 0; plane < 4; plane++)
        {
            Seq(vga, 2, (byte)(1 << plane));
            for (uint a = 0; a < 0x10000; a++)
            {
                vga.WriteMemory(0xA0000 + a, (byte)random.Next(256));
            }
        }

        Seq(vga, 2, 0x0F);
    }

    private static (int W, int H) Expected(Mode mode) => mode switch
    {
        Mode.Vga13 => (320, 200),
        Mode.Vga12 => (640, 480),
        Mode.Vga10 => (640, 350),
        _ => (0, 0),
    };

    // ---- (a) renderer cost ----

    [Fact]
    public void A_RenderCost_PerMode()
    {
        if (!Enabled)
        {
            return;
        }

        PcFrameRenderer renderer = new(BuiltInRetroFont.Instance);
        foreach (Mode mode in Enum.GetValues<Mode>())
        {
            VgaAdapter vga = new();
            SetMode(vga, mode);
            uint[] bgra = new uint[Width * vga.PictureHeight];
            if (mode != Mode.Text03)
            {
                Assert.True(vga.IsGraphics);
                Assert.Equal(Expected(mode), (vga.GraphicsWidth, vga.GraphicsHeight));
            }
            else
            {
                Assert.False(vga.IsGraphics);
            }

            double render = BestMsPerCall(200, () => renderer.Render(vga, monochrome: false, bgra));
            string copy = "-";
            if (mode != Mode.Text03)
            {
                byte[] indices = new byte[vga.GraphicsWidth * vga.GraphicsHeight];
                copy = BestMsPerCall(200, () => vga.CopyGraphicsFrameTo(indices)).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            renderer.Render(vga, false, bgra);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            output.WriteLine($"(a) {mode,-7} Render = {render:F3} ms/frame, CopyGraphicsFrameTo = {copy} ms, alloc/frame = {allocated} B");
        }
    }

    private static double BestMsPerCall(int calls, Action action)
    {
        for (int i = 0; i < 20; i++)
        {
            action();
        }

        double best = double.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < calls; i++)
            {
                action();
            }

            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds / calls);
        }

        return best;
    }

    // ---- (b) StepFrame speed with and without a renderer thread ----

    private PcEmulatorSession Session386(int guestSegment)
    {
        string bios = Path.Combine(_folder, "bios.bin");
        byte[] image = new byte[0x10000];
        Array.Fill(image, (byte)0xF4);
        // E000: MOV AX,A000 / MOV ES,AX / loop: INC BYTE ES:[DI] / INC DI / JMP loop  (busy guest writing to video memory)
        // or JMP $ (a guest that only spins).
        // (same loop on segment 1000h = plain RAM).
        byte[] guest = guestSegment != 0 ? [0xB8, 0x00, (byte)(guestSegment >> 8), 0x8E, 0xC0, 0x26, 0xFE, 0x05, 0x47, 0xEB, 0xFA] : [0xEB, 0xFE];
        guest.CopyTo(image, 0xE000);
        new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(image, 0xFFF0);
        File.WriteAllBytes(bios, image);
        string vga = Path.Combine(_folder, "vga.bin");
        byte[] option = new byte[0x2000];
        option[0] = 0x55; option[1] = 0xAA; option[2] = 0x10;
        File.WriteAllBytes(vga, option);
        PcEmulatorSession session = new(name => name switch
        {
            PcEmulatorSession.Bios386File => bios,
            PcEmulatorSession.VgaOptionRomFile => vga,
            _ => null,
        }, cmosDirectory: Path.Combine(_folder, "cmos"));
        Assert.True(session.SelectProfile(Pc386SessionTests.Profile));
        Assert.Equal(20_000_000, session.ClockHz);
        _ = session.StepFrame();
        return session;
    }

    private static VgaAdapter VgaOf(PcEmulatorSession session)
    {
        object build = typeof(PcEmulatorSession).GetField("_build", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
        return Assert.IsType<VgaAdapter>(build.GetType().GetProperty("Video")!.GetValue(build));
    }

    [Fact]
    public void B_StepFrameSpeed_WithAndWithoutRenderer()
    {
        if (!Enabled)
        {
            return;
        }

        foreach ((Mode mode, int segment) in new[] { (Mode.Text03, 0), (Mode.Text03, 0x1000), (Mode.Text03, 0xA000), (Mode.Vga12, 0xA000) })
        foreach (bool paced in new[] { false, true })
        {
            using PcEmulatorSession session = Session386(segment);
            SetMode(VgaOf(session), mode);
            foreach (int renderer in new[] { 0, 16, -1 })
            {
                Result best = default;
                for (int run = 0; run < 3; run++)
                {
                    Result result = RunFrames(session, paced ? 180 : 240, renderer, paced);
                    if (run == 0 || result.Speed > best.Speed)
                    {
                        best = result;
                    }
                }

                string label = renderer switch { 0 => "no renderer", 16 => "render every 16 ms", _ => "render back-to-back" };
                output.WriteLine($"(b) {mode,-6} guest={(segment switch { 0 => "JMP$", 0x1000 => "RAM-writes", _ => "VGA-writes" }),-10} {(paced ? "paced 60Hz" : "flat out"),-10} {label,-20}: {best.Speed:F2}x real time " +
                    $"({best.MsPerFrame:F2} ms/frame wall, max StepFrame {best.MaxStepMs:F1} ms); renders {best.RendersPerSecond:F1}/s, TryRender avg {best.AvgRenderMs:F2} ms max {best.MaxRenderMs:F1} ms");
            }
        }
    }

    private readonly record struct Result(double Speed, double MsPerFrame, double MaxStepMs, double RendersPerSecond, double AvgRenderMs, double MaxRenderMs);

    private static Result RunFrames(PcEmulatorSession session, int frames, int renderEveryMs, bool paced)
    {
        using ManualResetEventSlim stop = new();
        int renders = 0;
        double renderTotal = 0, renderMax = 0;
        Thread? thread = null;
        if (renderEveryMs != 0)
        {
            thread = new Thread(() =>
            {
                uint[] buffer = new uint[Width * session.FrameHeight];
                long version = -1;
                while (!stop.IsSet)
                {
                    long start = Stopwatch.GetTimestamp();
                    if (buffer.Length != Width * session.FrameHeight)
                    {
                        buffer = new uint[Width * session.FrameHeight];
                    }

                    bool drawn = session.TryRender(ref version, buffer);
                    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (drawn)
                    {
                        renders++;
                        renderTotal += ms;
                    }

                    renderMax = Math.Max(renderMax, ms);
                    if (renderEveryMs > 0)
                    {
                        _ = stop.Wait(renderEveryMs);
                    }
                }
            }) { IsBackground = true };
            thread.Start();
        }

        // paced: the RunLoop of MachineViewModelBase with UsesPreciseTiming=false (absolute deadline, WaitOne for the rest of the frame).
        using ManualResetEvent never = new(false);
        long period = (long)Math.Round(Stopwatch.Frequency * (1.0 / PcEmulatorSession.FramesPerSecond));
        double maxStep = 0;
        long begin = Stopwatch.GetTimestamp();
        long next = begin;
        for (int i = 0; i < frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            _ = session.StepFrame();
            maxStep = Math.Max(maxStep, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if (!paced)
            {
                continue;
            }

            next += period;
            long remaining = next - Stopwatch.GetTimestamp();
            if (remaining > 0)
            {
                _ = never.WaitOne(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
            }
            else if (remaining < -period * 4)
            {
                next = Stopwatch.GetTimestamp();
            }
        }

        double elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        stop.Set();
        thread?.Join();
        double emulated = frames * 1000.0 / PcEmulatorSession.FramesPerSecond;
        return new Result(emulated / elapsed, elapsed / frames, maxStep, renders * 1000.0 / elapsed, renders == 0 ? 0 : renderTotal / renders, renderMax);
    }

    // ---- (c) timer granularity and the 60 Hz loop ----

#pragma warning disable SYSLIB1054, CA5392 // LibraryImport would need AllowUnsafeBlocks in the test project
    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);
#pragma warning restore SYSLIB1054, CA5392

    [Fact]
    public void C_TimerGranularity_AndLoopPacing()
    {
        if (!Enabled)
        {
            return;
        }

        foreach (bool highResolution in new[] { false, true })
        {
            if (highResolution)
            {
                _ = timeBeginPeriod(1);
            }

            try
            {
                using ManualResetEvent never = new(false);
                foreach (int ms in new[] { 1, 2, 5, 10, 15, 16 })
                {
                    double total = 0, max = 0;
                    for (int i = 0; i < 20; i++)
                    {
                        long start = Stopwatch.GetTimestamp();
                        _ = never.WaitOne(TimeSpan.FromMilliseconds(ms));
                        double took = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        total += took;
                        max = Math.Max(max, took);
                    }

                    output.WriteLine($"(c) timeBeginPeriod(1)={highResolution,-5} WaitOne({ms,2} ms): avg {total / 20:F2} ms, max {max:F2} ms");
                }

                foreach (bool precise in new[] { false, true })
                {
                    (double fps, double meanInterval, double stdev, double maxInterval, double late) = SimulateLoop(precise, never, 300);
                    output.WriteLine($"(c) timeBeginPeriod(1)={highResolution,-5} loop UsesPreciseTiming={precise,-5}: {fps:F2} fps, interval mean {meanInterval:F2} ms, " +
                        $"stdev {stdev:F2} ms, max {maxInterval:F2} ms, frames >2 ms off the 16.67 ms grid {late:P0}");
                }
            }
            finally
            {
                if (highResolution)
                {
                    _ = timeEndPeriod(1);
                }
            }
        }
    }

    /// <summary>The RunLoop/WaitUntil of MachineViewModelBase (on screen, not unlimited) with a frame that costs nothing.</summary>
    private static (double Fps, double Mean, double Stdev, double Max, double Late) SimulateLoop(bool precise, WaitHandle cancelled, int frames)
    {
        double[] intervals = new double[frames];
        long period = (long)Math.Round(Stopwatch.Frequency * (1.0 / 60));
        long begin = Stopwatch.GetTimestamp();
        long next = begin;
        long previous = begin;
        for (int i = 0; i < frames; i++)
        {
            long now = Stopwatch.GetTimestamp();
            intervals[i] = (now - previous) * 1000.0 / Stopwatch.Frequency;
            previous = now;
            next += period;
            long remaining = next - Stopwatch.GetTimestamp();
            if (remaining > 0)
            {
                if (!precise)
                {
                    _ = cancelled.WaitOne(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
                }
                else
                {
                    double remainingMs = remaining * 1000.0 / Stopwatch.Frequency;
                    if (remainingMs > 2.5)
                    {
                        Thread.Sleep((int)(remainingMs - 2.0));
                    }

                    while (Stopwatch.GetTimestamp() < next)
                    {
                        Thread.SpinWait(40);
                    }
                }
            }
            else if (remaining < -period * (precise ? 3 : 4))
            {
                next = Stopwatch.GetTimestamp();
            }
        }

        double elapsed = (Stopwatch.GetTimestamp() - begin) * 1000.0 / Stopwatch.Frequency;
        Span<double> used = intervals.AsSpan(1);
        double mean = 0, max = 0;
        int late = 0;
        foreach (double v in used)
        {
            mean += v;
            max = Math.Max(max, v);
            late += Math.Abs(v - (1000.0 / 60)) > 2 ? 1 : 0;
        }

        mean /= used.Length;
        double variance = 0;
        foreach (double v in used)
        {
            variance += (v - mean) * (v - mean);
        }

        return (frames * 1000.0 / elapsed, mean, Math.Sqrt(variance / used.Length), max, (double)late / used.Length);
    }

    // ---- (d) rows of a 480/350-line mode in the 400-line frame ----

    [Fact]
    public void D_RowMapping_Of480And350LineModes()
    {
        if (!Enabled)
        {
            return;
        }

        PcFrameRenderer renderer = new(BuiltInRetroFont.Instance);
        foreach (Mode mode in new[] { Mode.Vga12, Mode.Vga10 })
        {
            VgaAdapter vga = new();
            SetMode(vga, mode);
            int rows = vga.GraphicsHeight;
            int height = vga.PictureHeight;
            uint[] bgra = new uint[Width * height];
            // Each source row carries its own number in its first 16 pixels (bit set = colour 15, clear = colour 0).
            for (uint a = 0; a < 0x10000; a++)
            {
                vga.WriteMemory(0xA0000 + a, 0);
            }

            for (int r = 0; r < rows; r++)
            {
                vga.WriteMemory((uint)(0xA0000 + (r * 80)), (byte)r);
                vga.WriteMemory((uint)(0xA0000 + (r * 80) + 1), (byte)(r >> 8));
            }

            renderer.Render(vga, monochrome: false, bgra);
            int[] seen = new int[rows];
            int parityBreaks = 0;
            int previous = -1;
            for (int y = 0; y < height; y++)
            {
                int value = 0;
                for (int x = 0; x < 8; x++)
                {
                    value |= (bgra[(y * Width) + x] != 0xFF000000 ? 1 : 0) << (7 - x);
                    value |= (bgra[(y * Width) + 8 + x] != 0xFF000000 ? 1 : 0) << (15 - x);
                }

                Assert.InRange(value, 0, rows - 1);
                seen[value]++;
                // Alternating 1-pixel lines (odd/even source rows) survive only if consecutive output rows alternate parity.
                if (previous >= 0 && (value & 1) == (previous & 1))
                {
                    parityBreaks++;
                }

                previous = value;
            }

            int shown = seen.Count(c => c > 0);
            int doubled = seen.Count(c => c > 1);
            output.WriteLine($"(d) {mode} {vga.GraphicsWidth}x{rows} -> {Width}x{height}: {shown} source rows shown, {rows - shown} dropped, {doubled} shown twice; " +
                $"alternating-line pattern broken at {parityBreaks} of {height - 1} output row pairs");
        }
    }
}
