using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

/// <summary>
/// Uprząż SingleStepTests/8088 (v2, https://github.com/SingleStepTests/8088, licencja MIT): ground truth z prawdziwego 8088
/// (rejestry, RAM, kolejka rozkazów, ślad magistrali per takt). Tylko pomiar, nic nie jest bramką — raport trafia do
/// %TEMP%\sst8088-report\ (report.json, report.md). Opis: docs/emulation/sst8088.md.
/// Zmienne środowiskowe: WPFAPP_SST8088=&lt;katalog v2 z *.json.gz i metadata.json&gt; (brak = test pomijany),
/// WPFAPP_SST8088_LIMIT=&lt;testów na plik, domyślnie 1000, 0 = wszystkie&gt;, WPFAPP_SST8088_FILTER=&lt;lista plików po przecinku, np. 27,80.1&gt;.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SingleStep8088Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions IndentedOptions = new() { WriteIndented = true };
    [Sst8088Fact]
    public async Task Run_AgainstSingleStepTests8088_WritesReport()
    {
        var dir = Environment.GetEnvironmentVariable("WPFAPP_SST8088")!;
        var limit = int.TryParse(Environment.GetEnvironmentVariable("WPFAPP_SST8088_LIMIT"), out var l) ? l : 1000;
        var filter = Environment.GetEnvironmentVariable("WPFAPP_SST8088_FILTER")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.ToUpperInvariant()).ToHashSet();

        var meta = SstMetadata.Load(Path.Combine(dir, "metadata.json"));
        var files = Directory.GetFiles(dir, "*.json.gz").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (filter is not null) files = files.Where(f => filter.Contains(StemOf(f).ToUpperInvariant())).ToList();
        Assert.NotEmpty(files);

        var runner = new SstRunner();
        var results = new List<FileResult>();
        foreach (var file in files)
        {
            var stem = StemOf(file);
            var result = await runner.RunFileAsync(file, stem, meta.Lookup(stem), limit);
            results.Add(result);
        }

        var outDir = Path.Combine(Path.GetTempPath(), "sst8088-report");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "report.json"),
            JsonSerializer.Serialize(results, IndentedOptions));
        var markdown = SstReport.Markdown(results, limit);
        File.WriteAllText(Path.Combine(outDir, "report.md"), markdown);
        output.WriteLine(markdown);
    }

    private static string StemOf(string path) => Path.GetFileName(path)[..^".json.gz".Length];
}

internal sealed class Sst8088FactAttribute : FactAttribute
{
    public Sst8088FactAttribute()
    {
        var dir = Environment.GetEnvironmentVariable("WPFAPP_SST8088");
        if (string.IsNullOrWhiteSpace(dir) || !File.Exists(Path.Combine(dir, "metadata.json")))
            Skip = "Brak wektorów SingleStepTests 8088: ustaw WPFAPP_SST8088 na katalog z metadata.json i *.json.gz (poza repo).";
    }
}

internal sealed record FileResult
{
    public string Opcode { get; init; } = "";
    public string Status { get; init; } = "";
    public string? Skipped { get; set; }
    public int Tests { get; set; }
    public int PassedFunctional { get; set; }
    public int FailedFunctional { get; set; }
    public int CycleMatch { get; set; }
    public int FailedCycles { get; set; }
    public int ShapeMatch { get; set; }
    public int TraceMatch { get; set; }
    public int QueueFullTests { get; set; }
    public int QueueFullCycleMatch { get; set; }
    public int QueueEmptyTests { get; set; }
    public int QueueEmptyCycleMatch { get; set; }
    public long CycleDeltaSum { get; set; }
    public int CycleDeltaMin { get; set; }
    public int CycleDeltaMax { get; set; }
    public string? FirstFailFunctional { get; set; }
    public string? FirstFailCycles { get; set; }
    public string? FirstFailTrace { get; set; }
}

internal sealed class SstMetadata
{
    private readonly JsonElement _opcodes;
    private SstMetadata(JsonElement opcodes) => _opcodes = opcodes;

    public static SstMetadata Load(string path)
    {
        var doc = JsonDocument.Parse(File.ReadAllText(path));
        return new SstMetadata(doc.RootElement.GetProperty("opcodes").Clone());
    }

    /// <summary>Plik "27" albo "80.1" (opcode.reg) -> (status, maska flag niezdefiniowanych).</summary>
    public (string Status, int Mask) Lookup(string stem)
    {
        var parts = stem.Split('.');
        if (!_opcodes.TryGetProperty(parts[0].ToUpperInvariant(), out var entry)) return ("?", 0xFFFF);
        var status = "";
        var mask = 0xFFFF;
        void Apply(JsonElement e)
        {
            if (e.TryGetProperty("status", out var s)) status = s.GetString() ?? "";
            if (e.TryGetProperty("flags-mask", out var m)) mask = m.GetInt32();
        }
        Apply(entry);
        if (parts.Length > 1 && entry.TryGetProperty("reg", out var reg) && reg.TryGetProperty(parts[1], out var r)) Apply(r);
        return (status, mask);
    }
}

internal sealed class SstBus : IBus, IPortBus
{
    public readonly byte[] Memory = new byte[0x100000];
    private readonly List<int> _dirty = [];
    private readonly List<(int Address, byte Old)> _writes = [];
    public bool Logging;

    public IReadOnlyList<(int Address, byte Old)> Writes => _writes;

    public byte Read(uint address) => Memory[address & 0xFFFFF];

    public void Write(uint address, byte value)
    {
        var a = (int)(address & 0xFFFFF);
        if (Logging) _writes.Add((a, Memory[a]));
        _dirty.Add(a);
        Memory[a] = value;
    }

    /// <summary>Ustawia komórkę bez logowania (stan początkowy testu).</summary>
    public void Poke(int address, byte value)
    {
        var a = address & 0xFFFFF;
        _dirty.Add(a);
        Memory[a] = value;
    }

    public void Clear()
    {
        foreach (var a in _dirty) Memory[a] = 0;
        _dirty.Clear();
        _writes.Clear();
        Logging = false;
    }

    public byte In(ushort port) => 0xFF; // SST: każdy odczyt IN zwraca 0xFF
    public void Out(ushort port, byte value) { }
}

internal sealed class SstRunner
{
    private static readonly string[] RegNames = ["ax", "bx", "cx", "dx", "cs", "ss", "ds", "es", "sp", "bp", "si", "di", "ip", "flags"];

    private readonly SstBus _bus = new();
    private readonly Cpu8086 _cpu;

    public SstRunner() => _cpu = new Cpu8086(_bus, _bus, is8088: true, exactTimingEnabled: true);

    public async Task<FileResult> RunFileAsync(string path, string stem, (string Status, int Mask) meta, int limit)
    {
        var result = new FileResult { Opcode = stem, Status = meta.Status, CycleDeltaMin = int.MaxValue, CycleDeltaMax = int.MinValue };
        await using var file = File.OpenRead(path);
        await using var gz = new GZipStream(file, CompressionMode.Decompress);
        await foreach (var test in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(gz))
        {
            if (limit > 0 && result.Tests >= limit) break;
            RunOne(test, meta.Mask, result);
        }
        if (result.Tests == 0) result.Skipped = "brak testów w pliku";
        if (result.Tests == 0) result.CycleDeltaMin = result.CycleDeltaMax = 0;
        return result;
    }

    private void RunOne(JsonElement test, int flagMask, FileResult r)
    {
        var initial = test.GetProperty("initial");
        var final = test.GetProperty("final");
        var regs = initial.GetProperty("regs");
        var name = test.GetProperty("name").GetString();
        var idx = test.TryGetProperty("idx", out var idxEl) ? idxEl.GetInt32() : r.Tests;
        var bytes = test.GetProperty("bytes").EnumerateArray().Select(b => (byte)b.GetInt32()).ToArray();
        var queue = initial.GetProperty("queue").EnumerateArray().Select(b => (byte)b.GetInt32()).ToArray();
        var cycles = test.GetProperty("cycles");
        var expectedCycles = cycles.GetArrayLength();

        _bus.Clear();
        // SST: bajty pobrane poza instrukcją to NOP (0x90); lista "ram" nadpisuje to, co jest wymienione.
        var ipLinear = ((regs.GetProperty("cs").GetInt32() << 4) + regs.GetProperty("ip").GetInt32()) & 0xFFFFF;
        for (var i = bytes.Length; i < bytes.Length + 8; i++) _bus.Poke(ipLinear + i, 0x90);
        foreach (var cell in initial.GetProperty("ram").EnumerateArray())
            _bus.Poke(cell[0].GetInt32(), (byte)cell[1].GetInt32());

        _cpu.Reset();
        foreach (var reg in RegNames)
            _cpu.SetRegister(reg, regs.GetProperty(reg).GetInt32());
        _cpu.LoadPrefetchQueue(queue);
        if (queue.Length == 0) _cpu.PrimeEmptyQueueInstruction();

        _bus.Logging = true;
        int actualCycles;
        string? exception = null;
        try { actualCycles = _cpu.Step().Cycles; }
        catch (Exception ex) { actualCycles = -1; exception = $"{ex.GetType().Name}: {ex.Message}"; }

        r.Tests++;
        var label = $"#{idx} {name} [{Convert.ToHexString(bytes)}]";

        // --- funkcjonalnie: rejestry, flagi (maska), RAM ---
        var problem = exception ?? CompareState(initial, final, flagMask);
        if (problem is null) r.PassedFunctional++;
        else
        {
            r.FailedFunctional++;
            r.FirstFailFunctional ??= $"{label}: {problem}";
        }

        // --- czas: liczba taktów ---
        var queueFull = queue.Length > 0;
        if (queueFull) r.QueueFullTests++; else r.QueueEmptyTests++;
        if (exception is null)
        {
            var delta = actualCycles - expectedCycles;
            r.CycleDeltaSum += delta;
            r.CycleDeltaMin = Math.Min(r.CycleDeltaMin, delta);
            r.CycleDeltaMax = Math.Max(r.CycleDeltaMax, delta);
            if (delta == 0)
            {
                r.CycleMatch++;
                if (queueFull) r.QueueFullCycleMatch++; else r.QueueEmptyCycleMatch++;
            }
            else
            {
                r.FailedCycles++;
                r.FirstFailCycles ??= $"{label}: cycles {actualCycles} vs {expectedCycles} (queue {queue.Length} B)";
            }

            // --- ślad magistrali: kształt (T-stany) i pełny (T-stan + status + adres na T1) ---
            var (sstShape, sstFull) = SstTrace(cycles);
            var (ourShape, ourFull) = OurTrace(_cpu.LastStepBusTrace);
            if (sstShape == ourShape) r.ShapeMatch++;
            if (sstFull == ourFull) r.TraceMatch++;
            else r.FirstFailTrace ??= $"{label}: SST {Clip(sstFull)} | ours {Clip(ourFull)}";
        }
    }

    private static string Clip(string s) => s.Length <= 240 ? s : s[..240] + "...";

    private string? CompareState(JsonElement initial, JsonElement final, int flagMask)
    {
        var iregs = initial.GetProperty("regs");
        var fregs = final.GetProperty("regs");
        var sb = new StringBuilder();
        foreach (var reg in RegNames)
        {
            var expected = (fregs.TryGetProperty(reg, out var f) ? f : iregs.GetProperty(reg)).GetInt32();
            var actual = (int)_cpu.GetRegister(reg);
            if (reg == "flags") { expected &= flagMask; actual &= flagMask; }
            if (expected != actual)
                sb.Append(CultureInfo.InvariantCulture, $"{reg} {actual:X4} != {expected:X4}; ");
        }

        var expectedAddresses = new HashSet<int>();
        foreach (var cell in final.GetProperty("ram").EnumerateArray())
        {
            var address = cell[0].GetInt32() & 0xFFFFF;
            expectedAddresses.Add(address);
            var expected = cell[1].GetInt32();
            if (_bus.Memory[address] != expected)
                sb.Append(CultureInfo.InvariantCulture, $"mem[{address:X5}] {_bus.Memory[address]:X2} != {expected:X2}; ");
        }

        // niespodziewane zapisy: komórka zmieniona względem stanu początkowego, a nie ma jej w final.ram
        foreach (var (address, old) in _bus.Writes)
            if (!expectedAddresses.Contains(address) && _bus.Memory[address] != old && expectedAddresses.Add(address))
                sb.Append(CultureInfo.InvariantCulture, $"unexpected write mem[{address:X5}] {old:X2}->{_bus.Memory[address]:X2}; ");

        return sb.Length == 0 ? null : sb.ToString().TrimEnd();
    }

    /// <summary>[pin, adres, seg, mem, io, bhe, dane, status, T-stan, qop, qbajt] -> (same T-stany, T-stany + status + adres na T1).</summary>
    private static (string Shape, string Full) SstTrace(JsonElement cycles)
    {
        var shape = new StringBuilder();
        var full = new StringBuilder();
        foreach (var c in cycles.EnumerateArray())
        {
            var t = c[8].GetString();
            shape.Append(t).Append(' ');
            if (t == "T1") full.Append(CultureInfo.InvariantCulture, $"T1:{c[7].GetString()}:{c[1].GetInt32():X5} ");
            else full.Append(t).Append(' ');
        }
        return (shape.ToString().TrimEnd(), full.ToString().TrimEnd());
    }

    /// <summary>Wpisy "t:BUS:Tn:ADRES:DANE" lub "t:BUS:Ti" z <see cref="Cpu8086.LastStepBusTrace"/>.</summary>
    private static (string Shape, string Full) OurTrace(IReadOnlyList<string> trace)
    {
        var shape = new StringBuilder();
        var full = new StringBuilder();
        foreach (var entry in trace)
        {
            var p = entry.Split(':');
            var t = p[2];
            shape.Append(t).Append(' ');
            if (t == "T1") full.Append(CultureInfo.InvariantCulture, $"T1:{p[1]}:{p[3]} ");
            else full.Append(t).Append(' ');
        }
        return (shape.ToString().TrimEnd(), full.ToString().TrimEnd());
    }
}

internal static class SstReport
{
    private static string Pct(int a, int b) => b == 0 ? "-" : (100.0 * a / b).ToString("F1", CultureInfo.InvariantCulture);

    public static string Markdown(List<FileResult> results, int limit)
    {
        var sb = new StringBuilder();
        var tests = results.Sum(r => r.Tests);
        sb.AppendLine("# SingleStepTests/8088 - raport");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Limit testów na plik: {(limit == 0 ? "wszystkie" : limit)}; plików: {results.Count}; testów: {tests}.");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Funkcjonalnie (rejestry/flagi z maską/RAM): **{Pct(results.Sum(r => r.PassedFunctional), tests)} %**");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Liczba taktów zgodna: **{Pct(results.Sum(r => r.CycleMatch), tests)} %** (kolejka pełna: {Pct(results.Sum(r => r.QueueFullCycleMatch), results.Sum(r => r.QueueFullTests))} %, pusta: {Pct(results.Sum(r => r.QueueEmptyCycleMatch), results.Sum(r => r.QueueEmptyTests))} %)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Ślad magistrali: kształt T-stanów {Pct(results.Sum(r => r.ShapeMatch), tests)} %, pełny (status+adres na T1) {Pct(results.Sum(r => r.TraceMatch), tests)} %");
        sb.AppendLine();
        sb.AppendLine("| Opcode | Status | Testy | Funkcj. % | Takty % | Takty % (kolejka pełna) | Takty % (pusta) | Ślad kształt % | Ślad pełny % | Delta taktów min/śr/max |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---|");
        foreach (var r in results)
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {r.Opcode} | {r.Status} | {r.Tests} | {Pct(r.PassedFunctional, r.Tests)} | {Pct(r.CycleMatch, r.Tests)} | {Pct(r.QueueFullCycleMatch, r.QueueFullTests)} | {Pct(r.QueueEmptyCycleMatch, r.QueueEmptyTests)} | {Pct(r.ShapeMatch, r.Tests)} | {Pct(r.TraceMatch, r.Tests)} | {r.CycleDeltaMin}/{(r.Tests == 0 ? 0 : (double)r.CycleDeltaSum / r.Tests).ToString("F1", CultureInfo.InvariantCulture)}/{r.CycleDeltaMax} |");
        sb.AppendLine();
        sb.AppendLine("## Najgorsze 15 wg błędów funkcjonalnych");
        sb.AppendLine();
        foreach (var r in results.Where(r => r.FailedFunctional > 0).OrderByDescending(r => r.FailedFunctional).Take(15))
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {r.Opcode} ({r.Status}): {r.FailedFunctional}/{r.Tests}; pierwszy: {r.FirstFailFunctional}");
        return sb.ToString();
    }
}
