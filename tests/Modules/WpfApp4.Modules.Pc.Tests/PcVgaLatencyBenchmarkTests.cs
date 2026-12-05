using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>
/// Latency of the 386 VGA picture path: guest change / host key press -> first TryRender (and FrameBlender compose) that shows it.
/// Mirrors MachineViewModelBase: emulation thread paced at 60 Hz (UsesPreciseTiming=false, WaitOne, timeBeginPeriod(1)), and a WPF
/// DispatcherTimer(16 ms, Render) on an STA dispatcher thread that calls TryRender, FrameBlender.Push/Compose and WriteableBitmap.WritePixels.
/// Keys are delivered as WPF delivers them: on the dispatcher thread (BeginInvoke at Input priority) calling SetKey, which takes the
/// emulation lock. "old" re-creates the previous TryRender (lock(_sync) for the whole render, no snapshot) by reflection for comparison.
/// Only runs with WPFAPP4_PERF=1 (Release):
/// <c>$env:WPFAPP4_PERF=1; dotnet test tests/Modules/WpfApp4.Modules.Pc.Tests -c Release --filter FullyQualifiedName~PcVgaLatencyBenchmarkTests --logger "console;verbosity=detailed"</c>
/// </summary>
public sealed class PcVgaLatencyBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int Width = PcEmulatorSession.ScreenWidth;
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-vga-latency").FullName;

    private static bool Enabled => Environment.GetEnvironmentVariable("WPFAPP4_PERF") == "1";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

#pragma warning disable SYSLIB1054, CA5392
    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);
#pragma warning restore SYSLIB1054, CA5392

    // Guest (real mode, F000:E000): MOV AX,B800 / MOV ES,AX / MOV BYTE ES:[1],0F / MOV BYTE ES:[0],'0'
    // loop: IN AL,64 / TEST AL,1 / JZ loop / IN AL,60 / INC BYTE ES:[0] / JMP loop   (a DOS-style program polling the 8042 and echoing to text cell 0)
    private static readonly byte[] PollingGuest =
    [
        0xB8, 0x00, 0xB8, 0x8E, 0xC0,
        0x26, 0xC6, 0x06, 0x01, 0x00, 0x0F,
        0x26, 0xC6, 0x06, 0x00, 0x00, 0x30,
        0xE4, 0x64, 0xA8, 0x01, 0x74, 0xFA,
        0xE4, 0x60, 0x26, 0xFE, 0x06, 0x00, 0x00, 0xEB, 0xF1,
    ];

    private PcEmulatorSession CreateSession()
    {
        string bios = Path.Combine(_folder, "bios.bin");
        byte[] image = new byte[0x10000];
        Array.Fill(image, (byte)0xF4);
        PollingGuest.CopyTo(image, 0xE000);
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
        _ = session.StepFrame();
        return session;
    }

    private sealed class Probe(PcEmulatorSession session)
    {
        private static readonly FieldInfo SyncField = typeof(PcEmulatorSession).GetField("_sync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo VersionField = typeof(PcEmulatorSession).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo BuildField = typeof(PcEmulatorSession).GetField("_build", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo CaptureRequestedField = typeof(PcEmulatorSession).GetField("_captureRequested", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Emulates the proposed fix: every present asks for the snapshot at the end of the frame being emulated.
        public void RequestCapture() => CaptureRequestedField.SetValue(session, true);
        private readonly PcFrameRenderer _oldRenderer = new(BuiltInRetroFont.Instance);

        public Lock Sync { get; } = (Lock)SyncField.GetValue(session)!;

        public long Version => (long)VersionField.GetValue(session)!;

        // The TryRender before the change: the whole render under the emulation lock (waits for a running frame).
        public bool OldTryRender(ref long lastVersion, Span<uint> bgra)
        {
            lock (Sync)
            {
                long version = Version;
                if (lastVersion == version)
                {
                    return false;
                }

                lastVersion = version;
                object build = BuildField.GetValue(session)!;
                var video = (WpfApp4.Emu.Abstractions.IDevice)build.GetType().GetProperty("Video")!.GetValue(build)!;
                _oldRenderer.Render(video, monochrome: false, bgra);
                return true;
            }
        }
    }

    private readonly record struct FrameRecord(double Start, double End, long Version);

    private readonly record struct RenderRecord(double Time, long Version);

    private sealed class KeyEvent
    {
        public double Issued;      // the OS hands the key to WPF (BeginInvoke at Input priority)
        public double Handled;     // the dispatcher runs the key handler
        public double SetKeyDone;  // SetKey returned (it waited for the emulation lock)
        public double FirstVisible = double.NaN; // first composed frame whose cell differs
        public double FullVisible = double.NaN;  // first composed frame equal to the raw new frame (blending finished)
        public uint[] Baseline = [];
    }

    private sealed record RunResult(
        List<FrameRecord> Frames, List<RenderRecord> Renders, List<KeyEvent> Keys, List<double> TickIntervals, double Seconds, double AvgStepMs, double AvgPresentMs);

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public enum Design { Old, New, NewSticky, NewStickyPush }

    private static RunResult Run(PcEmulatorSession session, Design design, bool blend, double extraFrameMs, double seconds, int seed)
    {
        bool oldDesign = design == Design.Old;
        int pushQueued = 0;
        Probe probe = new(session);
        long origin = Stopwatch.GetTimestamp();
        double Now() => Ms(Stopwatch.GetTimestamp() - origin);

        List<FrameRecord> frames = new(1000);
        List<RenderRecord> renders = new(1000);
        List<KeyEvent> keys = [];
        List<double> tickIntervals = new(1000);
        using CancellationTokenSource cancel = new();
        double stepTotal = 0;
        double presentTotal = 0;
        int presents = 0;

        // ---- present (UI) thread: DispatcherTimer 16 ms at Render priority, as MachineViewModelBase ----
        Dispatcher? dispatcher = null;
        using ManualResetEventSlim ready = new();
        Thread ui = new(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.IsBackground = true;
        ui.Start();
        ready.Wait();

        FrameBlender blender = new();
        uint[] published = [];
        uint[] present = [];
        WriteableBitmap? bitmap = null;
        long presentedVersion = -1;
        double lastTick = double.NaN;
        KeyEvent? pending = null;
        bool keyDown = false;
        DispatcherTimer? timer = null;

        void Tick(object? sender, EventArgs e)
        {
            if (sender is null)
            {
                Volatile.Write(ref pushQueued, 0);
            }

            double now = Now();
            if (sender is not null)
            {
                if (!double.IsNaN(lastTick))
                {
                    tickIntervals.Add(now - lastTick);
                }

                lastTick = now;
            }

            long start = Stopwatch.GetTimestamp();
            int height = session.FrameHeight;
            if (published.Length != Width * height)
            {
                published = new uint[Width * height];
            }

            bool drawn = oldDesign ? probe.OldTryRender(ref presentedVersion, published) : session.TryRender(ref presentedVersion, published);
            if (design is Design.NewSticky or Design.NewStickyPush)
            {
                probe.RequestCapture();
            }

            if (!drawn)
            {
                return;
            }

            double renderedAt = Now();
            renders.Add(new RenderRecord(renderedAt, presentedVersion));
            if (present.Length != published.Length)
            {
                present = new uint[published.Length];
            }

            blender.Push(published, presentedVersion);
            blender.Compose(blend, present);
            if (bitmap is null || bitmap.PixelHeight != height)
            {
                bitmap = new WriteableBitmap(Width, height, 96, 96, PixelFormats.Bgra32, null);
            }

            bitmap.WritePixels(new Int32Rect(0, 0, Width, height), present, Width * 4, 0);
            presentTotal += Ms(Stopwatch.GetTimestamp() - start);
            presents++;

            if (pending is not null)
            {
                bool differs = !SameCell(present, pending.Baseline);
                if (differs && double.IsNaN(pending.FirstVisible))
                {
                    pending.FirstVisible = renderedAt;
                }

                if (differs && SameCell(present, CellOf(published)))
                {
                    pending.FullVisible = renderedAt;
                    pending = null;
                }
            }
        }

        dispatcher!.Invoke(() =>
        {
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, Tick, dispatcher);
            timer.Start();
        });

        // ---- key thread: a key every 60-120 ms, delivered on the dispatcher like a WPF KeyDown/KeyUp ----
        Thread keyThread = new(() =>
        {
            Random random = new(seed);
            while (!cancel.Token.WaitHandle.WaitOne(random.Next(60, 120)))
            {
                KeyEvent key = new() { Issued = Now() };
                _ = dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (pending is not null)
                    {
                        return; // previous one not shown yet: skip this one
                    }

                    key.Handled = Now();
                    key.Baseline = present.Length == 0 ? [] : CellOf(present);
                    keyDown = !keyDown;
                    _ = session.SetKey(0x3B, keyDown); // F1: set 2 05 / F0 05 through the 8042
                    key.SetKeyDone = Now();
                    keys.Add(key);
                    pending = key;
                });
            }
        }) { IsBackground = true };

        // ---- emulation thread: RunLoopCore with UsesPreciseTiming=false (RasterMachineViewModel) ----
        Thread loop = new(() =>
        {
            _ = timeBeginPeriod(1);
            try
            {
                WaitHandle cancelled = cancel.Token.WaitHandle;
                long period = (long)Math.Round(Stopwatch.Frequency * (1.0 / PcEmulatorSession.FramesPerSecond));
                long next = Stopwatch.GetTimestamp();
                while (!cancel.IsCancellationRequested)
                {
                    double s = Now();
                    if (extraFrameMs > 0)
                    {
                        // A heavier guest: the emulation lock is held longer, with the end-of-frame capture still at the very end.
                        lock (probe.Sync)
                        {
                            long until = Stopwatch.GetTimestamp() + (long)(extraFrameMs * Stopwatch.Frequency / 1000.0);
                            while (Stopwatch.GetTimestamp() < until)
                            {
                                Thread.SpinWait(20);
                            }

                            _ = session.StepFrame();
                        }
                    }
                    else
                    {
                        _ = session.StepFrame();
                    }

                    double end = Now();
                    if (design == Design.NewStickyPush && Interlocked.Exchange(ref pushQueued, 1) == 0)
                    {
                        // Proposed fix 2: the finished frame is presented at once (coalesced), the timer stays for idle repaint.
                        _ = dispatcher.BeginInvoke(DispatcherPriority.Render, () => Tick(null, EventArgs.Empty));
                    }

                    stepTotal += end - s;
                    frames.Add(new FrameRecord(s, end, probe.Version));
                    next += period;
                    long remaining = next - Stopwatch.GetTimestamp();
                    if (remaining > 0)
                    {
                        _ = cancelled.WaitOne(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
                    }
                    else if (remaining < -period * 4)
                    {
                        next = Stopwatch.GetTimestamp();
                    }
                }
            }
            finally
            {
                _ = timeEndPeriod(1);
            }
        }) { IsBackground = true, Name = "pc-EmulatorLoop" };

        loop.Start();
        keyThread.Start();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        cancel.Cancel();
        keyThread.Join();
        loop.Join();
        dispatcher.Invoke(() => timer!.Stop());
        dispatcher.InvokeShutdown();
        ui.Join();
        double elapsed = Now();
        return new RunResult(frames, renders, keys, tickIntervals, elapsed / 1000.0, frames.Count == 0 ? 0 : stepTotal / frames.Count, presents == 0 ? 0 : presentTotal / presents);
    }

    private static uint[] CellOf(uint[] frame)
    {
        uint[] cell = new uint[8 * 16];
        if (frame.Length < Width * 16)
        {
            return cell;
        }

        for (int y = 0; y < 16; y++)
        {
            frame.AsSpan(y * Width, 8).CopyTo(cell.AsSpan(y * 8, 8));
        }

        return cell;
    }

    private static bool SameCell(uint[] frame, uint[] cell)
    {
        if (cell.Length == 0 || frame.Length < Width * 16)
        {
            return true;
        }

        for (int y = 0; y < 16; y++)
        {
            if (!frame.AsSpan(y * Width, 8).SequenceEqual(cell.AsSpan(y * 8, 8)))
            {
                return false;
            }
        }

        return true;
    }

    private static string Stats(List<double> values)
    {
        if (values.Count == 0)
        {
            return "n=0";
        }

        values.Sort();
        double P(double q) => values[Math.Min(values.Count - 1, (int)Math.Round(q * (values.Count - 1)))];
        return $"n={values.Count,4} min {values[0],5:F1} avg {values.Average(),5:F1} p50 {P(0.5),5:F1} p95 {P(0.95),5:F1} max {values[^1],5:F1} ms";
    }

    [Fact]
    public void E_InputToPicture_Latency()
    {
        if (!Enabled)
        {
            return;
        }

        _ = timeBeginPeriod(1); // the app holds it while the loop runs (process-wide), so the dispatcher timer sees it too
        try
        {
            string? only = Environment.GetEnvironmentVariable("WPFAPP4_LATENCY_EXTRA");
            double[] extras = only is null ? [0.0, 5.0] : [double.Parse(only, System.Globalization.CultureInfo.InvariantCulture)];
            foreach (double extra in extras)
            foreach (Design design in Enum.GetValues<Design>())
            foreach (bool blend in new[] { false, true })
            {
                using PcEmulatorSession session = CreateSession();
                RunResult r = Run(session, design, blend, extra, seconds: 7, seed: 7);
                Report(r, $"{design,-13} blend={(blend ? "on " : "off")} frame+{extra,2:F0}ms");
            }
        }
        finally
        {
            _ = timeEndPeriod(1);
        }
    }

    private void Report(RunResult r, string label)
    {
        // (a) a guest change at a uniformly random point of frame N -> first TryRender returning a version >= N.
        Random random = new(3);
        List<double> guestToRender = [];
        List<double> endToRender = [];
        int renderIndex = 0;
        int neverShown = 0;
        long previousShown = long.MinValue;
        foreach (FrameRecord frame in r.Frames)
        {
            while (renderIndex < r.Renders.Count && r.Renders[renderIndex].Version < frame.Version)
            {
                renderIndex++;
            }

            if (renderIndex >= r.Renders.Count)
            {
                break;
            }

            RenderRecord render = r.Renders[renderIndex];
            double change = frame.Start + (random.NextDouble() * (frame.End - frame.Start));
            guestToRender.Add(render.Time - change);
            endToRender.Add(render.Time - frame.End);
        }

        foreach (RenderRecord render in r.Renders)
        {
            if (previousShown != long.MinValue && render.Version - previousShown > 1)
            {
                neverShown += (int)(render.Version - previousShown - 1);
            }

            previousShown = render.Version;
        }

        List<double> keyToFirst = [.. r.Keys.Where(k => !double.IsNaN(k.FirstVisible)).Select(k => k.FirstVisible - k.Issued)];
        List<double> keyToFull = [.. r.Keys.Where(k => !double.IsNaN(k.FullVisible)).Select(k => k.FullVisible - k.Issued)];
        List<double> keyLock = [.. r.Keys.Select(k => k.SetKeyDone - k.Handled)];
        List<double> keyDispatch = [.. r.Keys.Select(k => k.Handled - k.Issued)];
        int unseen = r.Keys.Count(k => double.IsNaN(k.FullVisible));
        output.WriteLine($"== {label}: {r.Frames.Count / r.Seconds:F1} frames/s, StepFrame avg {r.AvgStepMs:F1} ms, renders {r.Renders.Count / r.Seconds:F1}/s, " +
            $"frames never drawn {neverShown} of {r.Frames.Count}, present avg {r.AvgPresentMs:F2} ms, timer tick {Stats([.. r.TickIntervals])}");
        output.WriteLine($"   (a) guest change -> TryRender : {Stats(guestToRender)}");
        output.WriteLine($"   (a) frame end    -> TryRender : {Stats(endToRender)}");
        output.WriteLine($"   (b) key issued   -> handler   : {Stats(keyDispatch)};  SetKey (lock wait): {Stats(keyLock)}");
        output.WriteLine($"   (b) key issued   -> first visible compose: {Stats(keyToFirst)}");
        output.WriteLine($"   (b) key issued   -> full  visible compose: {Stats(keyToFull)} (unseen {unseen})");
    }
}
