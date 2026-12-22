using System.Security.Cryptography;
using System.Globalization;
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

if (args is ["game", ..]) return GameRunner.Run(args[1..]);

var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
const string Usage = "Usage: verify --all|--profile ID [--timing fast|exact] [--assets FILE] [--output DIRECTORY]\n       game --help";
if (args is ["--help"] or ["verify", "--help"])
{
    Console.WriteLine(Usage);
    return 0;
}
try
{
    if (args.Length < 2 || args[0] != "verify" || (args[1] != "--all" && args[1] != "--profile"))
        throw new ArgumentException(Usage);
    string? id = null, assetsFile = null, output = null;
    var timing = "fast";
    var index = 2;
    if (args[1] == "--profile") id = Value();
    while (index < args.Length)
    {
        var key = args[index++];
        var value = Value();
        switch (key)
        {
            case "--timing": timing = value; break;
            case "--assets": assetsFile = value; break;
            case "--output": output = value; break;
            default: throw new ArgumentException($"Unknown option {key}");
        }
    }
    if (timing is not ("fast" or "exact")) throw new ArgumentException("Timing must be fast or exact.");
    var suite = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "suite.json")), options)
        ?? throw new InvalidDataException("Empty suite.");
    var cases = id is null ? suite : suite.Where(item => item.Id == id).ToArray();
    if (cases.Length == 0) throw new ArgumentException("No matching profile.");
    Dictionary<string, Assets>? assets = null;
    if (assetsFile is not null)
        assets = JsonSerializer.Deserialize<Dictionary<string, Assets>>(File.ReadAllText(assetsFile), options)
            ?? throw new InvalidDataException("Empty assets file.");
    var reports = new List<Report>();
    foreach (var item in cases)
    {
        var config = PcPresets.All.Single(p => p.Id == item.Id);
        var mapping = PcHardwareMapper.Map(PcModuleConfigurations.Catalog, config);
        var ram = mapping.Xt?.RamKb ?? mapping.At!.RamBytes / 1024;
        var busBits = CpuBusWidth(item, mapping);
        var valid = mapping.Board.Key == item.Board && mapping.Cpu == item.Cpu && mapping.ClockHz == item.ClockHz && ram == item.RamKb && busBits == item.BusBits;
        var report = new Report(item.Id, timing, valid ? "pass" : "fail", mapping.Board.Key, mapping.Cpu, busBits, mapping.ClockHz, ram,
            "skipped", "No local assets supplied.", [], ConfigurationSha256: PcProfileFingerprint.Compute(config));
        if (valid && assets is not null && assets.TryGetValue(item.Id, out var local))
        {
            try { report = RunBenchmarks(item, report, mapping, local, Path.GetDirectoryName(Path.GetFullPath(assetsFile!))!, timing); }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or TimeoutException)
            { report = report with { L2 = "fail", Detail = ex.Message }; }
        }
        reports.Add(report);
    }
    var json = JsonSerializer.Serialize(reports, options);
    Console.WriteLine(json);
    if (output is not null)
    {
        Directory.CreateDirectory(output);
        foreach (var report in reports)
        {
            File.WriteAllText(Path.Combine(output, report.Id + ".json"), JsonSerializer.Serialize(report, options));
            var markdown = $"# {report.Id}\n\nTiming: {report.Timing}\n\nL0: {report.L0}\n\nL2: {report.L2} — {report.Detail}\n\n" +
                string.Join("\n", report.Benchmarks.Select(b => FormattableString.Invariant($"- {b.Name}: {b.Result}; score {b.Score}; {b.BenchmarkSeconds?.ToString("F3", CultureInfo.InvariantCulture) ?? "unknown"} benchmark seconds; {b.ObservationCycles} cycles from launch to observation"))) + "\n";
            File.WriteAllText(Path.Combine(output, report.Id + ".md"), markdown);
        }
    }
    return reports.Any(report => report.L0 == "fail" || report.L2 == "fail" || assetsFile is not null && report.L2 != "pass") ? 1 : 0;

    string Value() => index < args.Length ? args[index++] : throw new ArgumentException("Missing option value.");
}
catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or JsonException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

static int CpuBusWidth(Case item, PcMapping mapping)
{
    var profile = new MachineProfile(item.Id, "8086", mapping.ClockHz, [], [], []);
    if (mapping.Xt is { } xt)
    {
        var cpu = (Cpu8086)PcMachine.Create(profile, new byte[8192], xt with { XtIde = false }).Machine.Cpu;
        return cpu.Is8088 ? 8 : 16;
    }
    var temporary = Directory.CreateTempSubdirectory("wpfapp4-profile-l0-");
    try
    {
        var at = PcAtMachine.Create(profile with { Cpu = "80286" }, hardware: mapping.At! with { CmosDirectory = temporary.FullName });
        return at.Machine.Cpu is Cpu80286 ? 16 : 0;
    }
    finally { Directory.Delete(temporary.FullName, recursive: true); }
}

static Report RunBenchmarks(Case item, Report report, PcMapping mapping, Assets assets, string directory, string timing)
{
    var temporary = Directory.CreateTempSubdirectory("wpfapp4-profile-verify-");
    try { return RunBenchmarksInDirectory(item, report, mapping, assets, directory, timing, temporary.FullName); }
    finally { Directory.Delete(temporary.FullName, recursive: true); }
}

static Report RunBenchmarksInDirectory(Case item, Report report, PcMapping mapping, Assets assets, string directory,
    string timing, string cmosDirectory)
{
    static void ValidateCommand(string command)
    {
        if (command.Length > 64 || !Regex.IsMatch(command, @"^[A-Za-z0-9_]{1,8}(?: /[A-Za-z0-9]{1,8})*\z"))
            throw new ArgumentException("Use a DOS 8.3 base command and optional slash switches.");
    }
    ValidateCommand(item.Dhrystone);
    if (assets.LandmarkCommand is not null) ValidateCommand(assets.LandmarkCommand);
    Regex? landmark = null;
    Regex? completion = null;
    if (assets.LandmarkCommand is not null)
    {
        if (string.IsNullOrWhiteSpace(assets.LandmarkResult)) throw new ArgumentException("Landmark result pattern required.");
        landmark = new Regex(assets.LandmarkResult, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (!landmark.GetGroupNames().Contains("score")) throw new ArgumentException("Landmark pattern requires a numeric named score group.");
        if (assets.LandmarkCompletion is not null)
        {
            if (string.IsNullOrWhiteSpace(assets.LandmarkCompletion))
                throw new ArgumentException("Landmark completion pattern cannot be empty.");
            completion = new Regex(assets.LandmarkCompletion, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
    }
    string Resolve(string path) => Path.GetFullPath(path, directory);
    var bios = File.ReadAllBytes(Resolve(assets.Bios));
    if ((mapping.At?.EgaAdapter == true || mapping.Xt?.EgaAdapter == true || mapping.Xt?.McgaAdapter == true) && assets.VideoRom is null)
        throw new ArgumentException("This profile requires a local video option ROM.");
    var video = assets.VideoRom is null ? Array.Empty<byte>() : File.ReadAllBytes(Resolve(assets.VideoRom));
    var floppy = Resolve(assets.Floppy);
    if (!File.Exists(floppy)) throw new FileNotFoundException("Local boot floppy is missing.", floppy);
    using (var stream = File.OpenRead(floppy))
        report = report with { Inputs = new Dictionary<string, string> {
            ["biosSha256"] = Convert.ToHexString(SHA256.HashData(bios)),
            ["videoSha256"] = Convert.ToHexString(SHA256.HashData(video)),
            ["floppySha256"] = Convert.ToHexString(SHA256.HashData(stream)) } };
    var profile = new MachineProfile(item.Id, mapping.At is null ? "8086" : "80286", mapping.ClockHz, [], [], []);
    var built = mapping.At is { } at
        ? PcAtMachine.Create(profile, bios, at with { ExactTiming = timing == "exact", CmosDirectory = cmosDirectory }, video)
        : PcMachine.Create(profile, bios, mapping.Xt! with { XtIde = false, ExactTiming = timing == "exact" }, video);
    var drives = ((FloppyDriveSet)built.Devices["floppy"]).Drives;
    drives[0].Insert(floppy, writable: false);
    var bus = built.Machine.Bus;
    Action<byte> send = bus switch
    {
        AtBus atBus => value => { if (!atBus.KeyboardInput.TryEnqueueInput(value)) throw new InvalidOperationException("Keyboard queue full."); },
        PcBus pcBus => pcBus.TypeCharacter,
        _ => throw new InvalidOperationException("Unsupported PC bus.")
    };
    void Type(string command)
    {
        foreach (var ch in command + "\r") send((byte)ch);
    }
    var display = (IPcMachineDisplay)built.Devices["video"];
    var cells = new byte[80 * 25];
    var attributes = new ushort[cells.Length];
    string Screen()
    {
        display.CopyFrameTo(cells, attributes);
        return string.Create(cells.Length, cells, (chars, source) =>
        {
            for (var i = 0; i < chars.Length; i++) chars[i] = source[i] is >= 32 and < 127 ? (char)source[i] : ' ';
        });
    }
    built.Machine.Reset();
    var results = new List<Bench>();
    var stage = 0;
    long started = 0;
    var dateAccepted = false;
    var timeAccepted = false;
    for (long cycles = 0; cycles < mapping.ClockHz * 180; cycles += 200_000)
    {
        built.Machine.Run(200_000, CancellationToken.None);
        var screen = Screen();
        var prompt = Math.Max(screen.LastIndexOf("A:\\>", StringComparison.Ordinal), screen.LastIndexOf("C:\\>", StringComparison.Ordinal));
        if (stage == 0 && !dateAccepted && screen.Contains("Enter new date", StringComparison.OrdinalIgnoreCase)) { send((byte)'\r'); dateAccepted = true; }
        else if (stage == 0 && !timeAccepted && screen.Contains("Enter new time", StringComparison.OrdinalIgnoreCase)) { send((byte)'\r'); timeAccepted = true; }
        else if (stage == 0 && prompt >= 0) { Type(item.Dhrystone); started = built.Machine.TotalCpuCycles; stage = 1; }
        else if (stage == 1)
        {
            var match = Regex.Match(screen, @"RESULT DHRY runs=(\d+) ticks=(\d+) dps=([\d.]+)", RegexOptions.CultureInvariant);
            if (!match.Success || prompt <= match.Index) continue;
            var ticks = long.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (ticks <= 0) throw new InvalidOperationException("Dhrystone reported zero ticks.");
            if (!double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dps) || !double.IsFinite(dps) || dps <= 0)
                throw new InvalidOperationException("Dhrystone reported an invalid rate.");
            Add("Dhrystone", match.Value, ticks / 18.2065, dps);
            if (assets.LandmarkCommand is null) return report with { L2 = "partial", Detail = "Landmark not supplied.", Benchmarks = results };
            if (landmark!.IsMatch(screen)) throw new ArgumentException("Landmark result already on screen.");
            Type(assets.LandmarkCommand);
            started = built.Machine.TotalCpuCycles;
            stage = 2;
        }
        else if (stage == 2 && landmark!.Match(screen) is { Success: true } result &&
                 (completion is null ? prompt > result.Index + result.Length :
                     completion.Match(screen) is { Success: true } done && done.Index > result.Index + result.Length))
        {
            if (result.Index / 80 != (result.Index + result.Length - 1) / 80 ||
                result.Value.Trim().Equals(assets.LandmarkCommand, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Landmark pattern must match a result line, not the command.");
            if (!double.TryParse(result.Groups["score"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var score) || !double.IsFinite(score) || score <= 0)
                throw new InvalidOperationException("Landmark reported an invalid score.");
            Add("Landmark", result.Value.Trim(), null, score);
            return report with { L2 = "pass", Detail = "Guest result markers observed.", Benchmarks = results };
        }
    }
    var finalScreen = Screen();
    var tail = string.Join(" | ", Enumerable.Range(0, 25).Select(row => finalScreen.Substring(row * 80, 80).Trim())
        .Where(line => line.Length > 0).TakeLast(6));
    return report with { L2 = "fail", Detail = $"Guest cycle budget exhausted at stage {stage}: {tail}", Benchmarks = results };

    void Add(string name, string result, double? seconds, double score)
    {
        var elapsed = built.Machine.TotalCpuCycles - started;
        results.Add(new Bench(name, result, score, seconds, seconds is null ? null : (long)Math.Round(seconds.Value * mapping.ClockHz), elapsed));
    }
}

internal sealed record Case(string Id, string Board, string Cpu, int BusBits, long ClockHz, int RamKb, string Dhrystone);
internal sealed record Assets(string Bios, string Floppy, string? VideoRom, string? LandmarkCommand, string? LandmarkResult,
    string? LandmarkCompletion);
internal sealed record Bench(string Name, string Result, double Score, double? BenchmarkSeconds, long? BenchmarkCyclesEstimate, long ObservationCycles);
internal sealed record Report(string Id, string Timing, string L0, string Board, string Cpu, int BusBits, long ClockHz, int RamKb,
    string L2, string Detail, IReadOnlyList<Bench> Benchmarks, IReadOnlyDictionary<string, string>? Inputs = null,
    string? ConfigurationSha256 = null);
