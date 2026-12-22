using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.RasterDisplay.Glyphs;

internal static class GameRunner
{
    private const string Usage = "Usage: game --scenario FILE --output DIRECTORY [--baseline REPORT] | game compare --actual REPORT --baseline REPORT";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private static readonly uint[] Rgbi =
    [
        0x000000, 0x0000AA, 0x00AA00, 0x00AAAA, 0xAA0000, 0xAA00AA, 0xAA5500, 0xAAAAAA,
        0x555555, 0x5555FF, 0x55FF55, 0x55FFFF, 0xFF5555, 0xFF55FF, 0xFFFF55, 0xFFFFFF
    ];

    public static int Run(string[] args)
    {
        if (args is ["--help"] or []) { Console.WriteLine(Usage); return 0; }
        try
        {
            bool compare = args[0] == "compare";
            var flags = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = compare ? 1 : 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length || !flags.TryAdd(args[i], args[i + 1]) ||
                    !(compare ? args[i] is "--actual" or "--baseline" : args[i] is "--scenario" or "--output" or "--baseline"))
                    throw new ArgumentException(Usage);
            }
            string Required(string key) => flags.TryGetValue(key, out var value) ? value : throw new ArgumentException(Usage);
            if (compare)
            {
                var match = Matches(Read<GameReport>(Required("--actual")), Read<GameReport>(Required("--baseline")));
                Console.WriteLine(match ? "pass" : "fail");
                return match ? 0 : 1;
            }
            var scenarioPath = Path.GetFullPath(Required("--scenario"));
            var scenario = Read<GameScenario>(scenarioPath);
            Validate(scenario);
            var output = Path.GetFullPath(Required("--output"));
            if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
                throw new IOException("Output directory must be empty.");
            var baseline = flags.TryGetValue("--baseline", out var path) ? Read<GameReport>(path) : null;
            Directory.CreateDirectory(output);
            var report = Execute(scenario, Path.GetDirectoryName(scenarioPath)!, output);
            if (baseline is not null)
            {
                bool match = Matches(report, baseline);
                report = report with { BaselineMatch = match, Verdict = match ? "pass" : "fail",
                    Detail = !match && report.Verdict == "pass" ? "Baseline mismatch." : report.Detail };
            }
            File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, Json));
            Console.WriteLine(report.Verdict);
            return report.Verdict == "pass" ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or JsonException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    private static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json)
        ?? throw new InvalidDataException("Empty JSON.");

    private static void Validate(GameScenario s)
    {
        if (string.IsNullOrWhiteSpace(s.Id) || string.IsNullOrWhiteSpace(s.Profile) || string.IsNullOrWhiteSpace(s.Bios) ||
            s.Timing is not ("fast" or "exact") || s.BootCycles <= 0 || s.Steps is null ||
            s.MinimumRms is < 0 or > 32768 || !double.IsFinite(s.MinimumRms))
            throw new ArgumentException("Invalid scenario.");
        var captures = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "final" };
        foreach (var step in s.Steps)
        {
            if (step is null || (step.Text is not null ? 1 : 0) + (step.Key is not null ? 1 : 0) +
                (step.WaitFor is not null ? 1 : 0) + (step.Cycles is not null ? 1 : 0) +
                (step.Capture is not null ? 1 : 0) != 1)
                throw new ArgumentException("Each step must have one action.");
            if (step.Cycles is <= 0 || step.WaitFor is not null && (string.IsNullOrEmpty(step.WaitFor) || step.TimeoutCycles <= 0) ||
                step.Text is not null && step.Text.Any(c => c is not (>= ' ' and <= '~') and not ('\r' or '\n' or '\t' or '\b')) ||
                step.Key is null && step.Down is not null ||
                step.Key is not null && (!Keys.ContainsKey(step.Key) || step.Down is null) ||
                step.Capture is not null && (!Regex.IsMatch(step.Capture, @"^[A-Za-z0-9_-]+\z") || !captures.Add(step.Capture)))
                throw new ArgumentException("Invalid step.");
        }
    }

    private static GameReport Execute(GameScenario s, string directory, string output)
    {
        var preset = PcPresets.All.SingleOrDefault(p => p.Id == s.Profile)
            ?? throw new ArgumentException("Unknown profile.");
        var mapping = PcHardwareMapper.Map(PcModuleConfigurations.Catalog, preset);
        if (mapping.Pc386 is not null || mapping.At is null && mapping.Xt is null)
            throw new ArgumentException("Game runner supports XT and AT profiles.");
        string Resolve(string path) => Path.GetFullPath(path, directory);
        byte[] Bytes(string? path) => path is null ? [] : File.ReadAllBytes(Resolve(path));
        var bios = Bytes(s.Bios);
        var videoRom = Bytes(s.VideoRom);
        var xtRom = Bytes(s.XtIdeRom);
        if (mapping.At is not null && xtRom.Length != 0)
            throw new ArgumentException("XT-IDE ROM requires an XT profile.");
        var hashes = new Dictionary<string, string>
        {
            ["bios"] = Hash(bios), ["video"] = Hash(videoRom), ["xtIde"] = Hash(xtRom)
        };
        string HashFile(string path) { using var file = File.OpenRead(Resolve(path)); return Convert.ToHexString(SHA256.HashData(file)); }
        if (s.HardDisk is not null) hashes["hardDisk"] = HashFile(s.HardDisk);
        if (s.Floppy is not null) hashes["floppy"] = HashFile(s.Floppy);
        var fingerprint = Hash(JsonSerializer.SerializeToUtf8Bytes(s, Json));
        var profile = new MachineProfile(s.Profile, mapping.At is null ? "8086" : "80286", mapping.ClockHz, [], [], []);
        var temporary = Directory.CreateTempSubdirectory("wpfapp4-game-");
        try
        {
            var built = mapping.At is { } at
                ? PcAtMachine.Create(profile, bios, at with { ExactTiming = s.Timing == "exact", CmosDirectory = temporary.FullName, HardDiskInstalled = s.HardDisk is not null }, videoRom)
                : PcMachine.Create(profile, bios, mapping.Xt! with { ExactTiming = s.Timing == "exact" }, videoRom, xtRom);
            var bus = built.Machine.Bus;
            try
            {
                if (s.HardDisk is not null)
                {
                    var drive = bus switch
                    {
                        AtBus driveBus => driveBus.HardDriveC,
                        PcBus { XtIde: not null } pcBus => pcBus.XtIde.Drive,
                        _ => throw new ArgumentException("Profile has no hard disk controller.")
                    };
                    drive.Insert(Resolve(s.HardDisk), writable: false);
                    // Match the session's CMOS synchronization after mounting an AT disk.
                    if (bus is AtBus atBus && drive.Geometry is { } geometry)
                        AtFixedDiskTypes.WriteCmos(atBus.Cmos, geometry.Cylinders, geometry.Heads,
                            geometry.SectorsPerTrack, allowUserType47: false);
                }
                if (s.Floppy is not null)
                    ((FloppyDriveSet)built.Devices["floppy"]).Drives[0].Insert(Resolve(s.Floppy), writable: false);
                Action<byte> send = bus switch
                {
                    AtBus atBus => b => { if (!atBus.KeyboardInput.TryEnqueueInput(b)) throw new InvalidOperationException("Keyboard queue full."); },
                    PcBus pcBus => pcBus.TypeCharacter,
                    _ => throw new InvalidOperationException("Unsupported bus.")
                };
                void Key(string name, bool down)
                {
                    var key = Keys[name];
                    if (bus is PcBus pc) pc.SetKey(key.Set1, down);
                    else if (bus is AtBus atBus && !atBus.KeyboardController.TrySendKey(key.Set2, down, key.Extended))
                        throw new InvalidOperationException("Keyboard controller rejected key.");
                }
                var display = (IPcMachineDisplay)built.Devices["video"];
                var audio = (IAudioStreamSource)bus;
                var captures = new List<GameCapture>();
                var samples = new short[512];
                double squares = 0;
                long sampleCount = 0, drained = 0;
                long start = 0;
                bool measuring = false;
                built.Machine.Reset();
                void Drain(long target, bool flush)
                {
                    while (target > drained && (flush || target - drained >= samples.Length))
                    {
                        int size = (int)Math.Min(samples.Length, target - drained);
                        int n = audio.ReadSamples(samples.AsSpan(0, size));
                        if (n == 0) break;
                        for (int i = 0; i < n; i++, drained++)
                        {
                            if (!measuring || drained < start * audio.SampleRate / mapping.ClockHz) continue;
                            squares += (double)samples[i] * samples[i];
                            sampleCount++;
                        }
                    }
                }
                void Advance(long count)
                {
                    long end = checked(built.Machine.TotalCpuCycles + count);
                    while (built.Machine.TotalCpuCycles < end)
                    {
                        built.Machine.Run((int)Math.Min(200_000, end - built.Machine.TotalCpuCycles), CancellationToken.None);
                        // Keep the mixer primed with 200 ms of emulated audio before draining.
                        long target = Math.Max(0, built.Machine.TotalCpuCycles * audio.SampleRate / mapping.ClockHz - audio.SampleRate / 5);
                        Drain(target, flush: false);
                    }
                }
                string ScreenText()
                {
                    if (display is IPcGraphicsDisplay { IsGraphics: true }) return "";
                    byte[] cells = new byte[2000];
                    display.CopyFrameTo(cells, new ushort[2000]);
                    return Encoding.ASCII.GetString(cells);
                }
                bool Wait(string text, long limit)
                {
                    long deadline = checked(built.Machine.TotalCpuCycles + limit);
                    while (!ScreenText().Contains(text, StringComparison.OrdinalIgnoreCase))
                    {
                        if (built.Machine.TotalCpuCycles >= deadline) return false;
                        Advance(Math.Min(200_000, deadline - built.Machine.TotalCpuCycles));
                    }
                    return true;
                }
                void Capture(string name)
                {
                    var image = Picture(display, out int width, out int height, out bool nonBlank);
                    var file = name + ".ppm";
                    File.WriteAllBytes(Path.Combine(output, file), image);
                    captures.Add(new GameCapture(name, file, Hash(image), width, height, nonBlank, built.Machine.TotalCpuCycles));
                }
                bool ok = s.BootPrompt is null || Wait(s.BootPrompt, s.BootCycles);
                string detail = ok ? "Completed." : "Boot prompt timed out.";
                if (ok)
                {
                    start = built.Machine.TotalCpuCycles;
                    measuring = true;
                    foreach (var step in s.Steps)
                    {
                        if (step.Text is not null) foreach (char c in step.Text) send((byte)c);
                        else if (step.Key is not null) Key(step.Key, step.Down!.Value);
                        else if (step.Cycles is { } cycles) Advance(cycles);
                        else if (step.Capture is not null) Capture(step.Capture);
                        else if (step.WaitFor is not null && !Wait(step.WaitFor, step.TimeoutCycles))
                        { ok = false; detail = "Text wait timed out: " + step.WaitFor; break; }
                    }
                }
                Capture("final");
                if (measuring) Drain(built.Machine.TotalCpuCycles * audio.SampleRate / mapping.ClockHz, flush: true);
                var screen = ScreenText();
                var screenLines = screen.Length == 2000
                    ? string.Join("\n", Enumerable.Range(0, 25).Select(row => screen.Substring(row * 80, 80).TrimEnd())).TrimEnd()
                    : "";
                double rms = sampleCount == 0 ? 0 : Math.Sqrt(squares / sampleCount);
                if (ok && (s.RequireNonBlank && !captures[^1].NonBlank || rms < s.MinimumRms ||
                    s.ExpectedText is not null && !screen.Contains(s.ExpectedText, StringComparison.OrdinalIgnoreCase)))
                { ok = false; detail = "Final screen or audio expectation failed."; }
                string cpuAddress = built.Machine.Cpu switch
                {
                    Cpu8086 cpu => $"{cpu.GetRegister("CS"):X4}:{cpu.GetRegister("IP"):X4}",
                    Cpu80286 cpu => $"{cpu.GetRegister("CS"):X4}:{cpu.GetRegister("IP"):X4}",
                    _ => ""
                };
                return new GameReport(1, s.Id, s.Profile, s.Timing, PcProfileFingerprint.Compute(preset), fingerprint, hashes,
                    ok ? "pass" : "fail", detail, captures, rms, sampleCount, audio.SampleRate, built.Machine.TotalCpuCycles, start,
                    ScreenText: screenLines, CpuAddress: cpuAddress);
            }
            finally
            {
                if (bus is AtBus atBus) { atBus.HardDriveC.Dispose(); atBus.HardDriveD.Dispose(); }
                if (bus is PcBus pcBus) pcBus.XtIde?.Drive.Dispose();
                foreach (var drive in ((FloppyDriveSet)built.Devices["floppy"]).Drives) drive.Eject();
            }
        }
        finally { Directory.Delete(temporary.FullName, recursive: true); }
    }

    private static bool Matches(GameReport actual, GameReport baseline)
    {
        static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
        static bool Valid(GameReport r) => r.Version == 1 && r.Verdict == "pass" &&
            !string.IsNullOrWhiteSpace(r.Id) && !string.IsNullOrWhiteSpace(r.Profile) && r.Timing is "fast" or "exact" &&
            ValidHash(r.ConfigurationSha256) && ValidHash(r.ScenarioSha256) && r.Inputs is { Count: >= 3 } &&
            r.Inputs.Values.All(ValidHash) && r.Captures is { Count: > 0 } &&
            r.Captures.All(c => c is not null && !string.IsNullOrWhiteSpace(c.Name) && ValidHash(c.Sha256)) &&
            r.Captures[^1].Name == "final" && r.SampleRate > 0 && r.SampleCount >= 0 &&
            double.IsFinite(r.Rms) && r.Rms is >= 0 and <= 32768 && r.BootCycles >= 0 && r.Cycles >= r.BootCycles;
        if (!Valid(actual) || !Valid(baseline)) return false;
        return actual.Id == baseline.Id && actual.Profile == baseline.Profile && actual.Timing == baseline.Timing &&
            actual.ConfigurationSha256 == baseline.ConfigurationSha256 && actual.ScenarioSha256 == baseline.ScenarioSha256 &&
            actual.Inputs.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(baseline.Inputs.OrderBy(p => p.Key, StringComparer.Ordinal)) &&
            actual.Captures.Select(c => (c.Name, c.Sha256, c.Cycles)).SequenceEqual(baseline.Captures.Select(c => (c.Name, c.Sha256, c.Cycles))) &&
            actual.Cycles == baseline.Cycles && actual.BootCycles == baseline.BootCycles &&
            actual.SampleRate == baseline.SampleRate && actual.SampleCount == baseline.SampleCount && actual.Rms == baseline.Rms;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static byte[] Picture(IPcMachineDisplay display, out int width, out int height, out bool nonBlank)
    {
        uint[] pixels;
        if (display is IPcGraphicsDisplay { RendersRaster: true } graphics)
        {
            width = graphics.RasterWidth; height = graphics.RasterHeight;
            if (width <= 0 || height <= 0 || (long)width * height > 720 * 600) throw new InvalidOperationException("Invalid raster size.");
            var indices = new byte[width * height];
            graphics.CopyGraphicsFrameTo(indices);
            var palette = new uint[256];
            if (graphics is IPcDacDisplay dac) dac.CopyDacPaletteTo(palette);
            else if (graphics is EgaAdapter)
                for (int i = 0; i < 64; i++)
                    palette[i] = (uint)((((i >> 2 & 1) * 170 + (i >> 5 & 1) * 85) << 16) |
                        (((i >> 1 & 1) * 170 + (i >> 4 & 1) * 85) << 8) | ((i & 1) * 170 + (i >> 3 & 1) * 85));
            else Rgbi.CopyTo(palette, 0);
            pixels = indices.Select(i => palette[i]).ToArray();
        }
        else
        {
            width = 640; height = 400;
            pixels = new uint[width * height];
            var cells = new byte[2000]; var attrs = new ushort[2000];
            display.CopyFrameTo(cells, attrs);
            var font = Cp437RetroFont.Instance;
            for (int cell = 0; cell < cells.Length; cell++)
            {
                var rows = font.GetGlyphRows(cells[cell]);
                for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 8; x++)
                        pixels[((cell / 80 * 16 + y) * width) + cell % 80 * 8 + x] =
                            Rgbi[(rows[y] & (0x80 >> x)) != 0 ? attrs[cell] & 15 : attrs[cell] >> 4 & 7];
            }
        }
        nonBlank = pixels.Any(p => (p & 0xFFFFFF) != (pixels[0] & 0xFFFFFF));
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        var result = new byte[header.Length + pixels.Length * 3];
        header.CopyTo(result, 0);
        for (int i = 0, j = header.Length; i < pixels.Length; i++)
        { result[j++] = (byte)(pixels[i] >> 16); result[j++] = (byte)(pixels[i] >> 8); result[j++] = (byte)pixels[i]; }
        return result;
    }

    private static readonly Dictionary<string, (byte Set1, byte Set2, bool Extended)> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ENTER"] = (0x1C, 0x5A, false), ["ESC"] = (0x01, 0x76, false), ["SPACE"] = (0x39, 0x29, false),
        ["UP"] = (0x48, 0x75, true), ["DOWN"] = (0x50, 0x72, true), ["LEFT"] = (0x4B, 0x6B, true),
        ["RIGHT"] = (0x4D, 0x74, true), ["CTRL"] = (0x1D, 0x14, false), ["ALT"] = (0x38, 0x11, false),
        ["SHIFT"] = (0x2A, 0x12, false), ["F1"] = (0x3B, 0x05, false), ["F2"] = (0x3C, 0x06, false),
        ["F3"] = (0x3D, 0x04, false), ["F4"] = (0x3E, 0x0C, false), ["F5"] = (0x3F, 0x03, false),
        ["F6"] = (0x40, 0x0B, false), ["F7"] = (0x41, 0x83, false), ["F8"] = (0x42, 0x0A, false),
        ["F9"] = (0x43, 0x01, false), ["F10"] = (0x44, 0x09, false),
        ["A"] = (0x1E, 0x1C, false), ["B"] = (0x30, 0x32, false), ["C"] = (0x2E, 0x21, false),
        ["D"] = (0x20, 0x23, false), ["E"] = (0x12, 0x24, false), ["F"] = (0x21, 0x2B, false),
        ["G"] = (0x22, 0x34, false), ["H"] = (0x23, 0x33, false), ["I"] = (0x17, 0x43, false),
        ["J"] = (0x24, 0x3B, false), ["K"] = (0x25, 0x42, false), ["L"] = (0x26, 0x4B, false),
        ["M"] = (0x32, 0x3A, false), ["N"] = (0x31, 0x31, false), ["O"] = (0x18, 0x44, false),
        ["P"] = (0x19, 0x4D, false), ["Q"] = (0x10, 0x15, false), ["R"] = (0x13, 0x2D, false),
        ["S"] = (0x1F, 0x1B, false), ["T"] = (0x14, 0x2C, false), ["U"] = (0x16, 0x3C, false),
        ["V"] = (0x2F, 0x2A, false), ["W"] = (0x11, 0x1D, false), ["X"] = (0x2D, 0x22, false),
        ["Y"] = (0x15, 0x35, false), ["Z"] = (0x2C, 0x1A, false)
    };
}

internal sealed record GameScenario(string Id, string Profile, string Timing, string Bios, string? VideoRom, string? XtIdeRom,
    string? HardDisk, string? Floppy, string? BootPrompt, long BootCycles, GameStep[] Steps,
    bool RequireNonBlank = true, double MinimumRms = 0, string? ExpectedText = null);
internal sealed record GameStep(string? Text = null, string? Key = null, bool? Down = null, string? WaitFor = null,
    long TimeoutCycles = 0, long? Cycles = null, string? Capture = null);
internal sealed record GameCapture(string Name, string File, string Sha256, int Width, int Height, bool NonBlank, long Cycles);
internal sealed record GameReport(int Version, string Id, string Profile, string Timing, string ConfigurationSha256,
    string ScenarioSha256, Dictionary<string, string> Inputs, string Verdict, string Detail, List<GameCapture> Captures,
    double Rms, long SampleCount, int SampleRate, long Cycles, long BootCycles, bool? BaselineMatch = null,
    string? ScreenText = null, string? CpuAddress = null);
