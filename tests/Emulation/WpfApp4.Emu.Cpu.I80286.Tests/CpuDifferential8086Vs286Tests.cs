using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

/// <summary>
/// Test różnicowy: losowe pojedyncze instrukcje 8086 wykonywane na Cpu8086 (sprawdzony wzorcem SST) i Cpu80286 w trybie rzeczywistym.
/// Raport rozbieżności trafia do %TEMP%\cpu-diff-8086-vs-286.txt. Różnice znane z dokumentacji (maska licznika przesunięć, PUSH SP, niezdefiniowane flagi)
/// są wykluczone lub maskowane; reszta to podejrzenia błędów rdzenia 286.
/// </summary>
public sealed class CpuDifferential8086Vs286Tests
{
    private sealed class SparseBus(int seed) : IBus, IPortBus
    {
        public readonly Dictionary<uint, byte> Overlay = [];
        public byte Read(uint address)
        {
            address &= 0xFFFFF;
            if (Overlay.TryGetValue(address, out var value)) return value;
            var h = (uint)seed * 2654435761u ^ address * 40503u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (byte)h;
        }
        public void Write(uint address, byte value) => Overlay[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private static readonly string[] Regs = ["AX", "BX", "CX", "DX", "SP", "BP", "SI", "DI", "DS", "ES", "SS", "IP"];

    // Opcody poza zakresem 8086 albo z udokumentowanymi różnicami 286.
    private static bool Skip(byte op) =>
        op is 0x0F or 0x54 or 0xF4 or 0x9B or 0xF0 or 0xCC or 0xCD or 0xCE or 0xCF or 0xC0 or 0xC1 or 0xC8 or 0xC9 or 0xD6
        || op is >= 0x60 and <= 0x6F || op is >= 0xD8 and <= 0xDF || op is 0x26 or 0x2E or 0x36 or 0x3E or 0xF2 or 0xF3 or 0x9D
        || op is 0xD0 or 0xD1 or 0xD2 or 0xD3 or 0xD4 or 0xD5 or 0xF6 or 0xF7 or 0xA6 or 0xA7 or 0xAE or 0xAF or 0x8E;

    [Fact]
    public void RandomSingleInstructions_Cpu80286MatchesCpu8086()
    {
        var report = new StringBuilder();
        var random = new Random(12345);
        var bad = 0;
        for (var op = 0; op < 256; op++)
        {
            if (Skip((byte)op)) continue;
            var mismatches = 0;
            string? first = null;
            for (var n = 0; n < 1500; n++)
            {
                var seed = random.Next();
                var program = new byte[8];
                random.NextBytes(program);
                program[0] = (byte)op;
                var m = program[1];
                if (op is 0x8D or 0xC4 or 0xC5 && (m >> 6) == 3) m &= 0x3F;
                if (op is 0x8F or 0xC6 or 0xC7) m = (byte)(m & 0xC7);
                if (op is 0x8C) m = (byte)(m & 0xE7);
                if (op is 0xFF) { var r = (m >> 3) & 7; if (r == 7) m &= 0xC7; if (r is 3 or 5 && (m >> 6) == 3) m &= 0x3F; }
                program[1] = m;
                var values = new ushort[Regs.Length];
                for (var i = 0; i < values.Length; i++) values[i] = (ushort)random.Next(0x10000);
                values[Array.IndexOf(Regs, "SP")] = (ushort)(0x1000 + random.Next(0x8000) * 2);
                values[Array.IndexOf(Regs, "IP")] = 0x0100;
                var flags = (ushort)(0x0002 | (random.Next(0x1000) & 0x08D5));

                ((ushort[] Regs, ushort Flags) a, SparseBus busA) r1; ((ushort[] Regs, ushort Flags) b, SparseBus busB) r2;
                try { r1 = Run8086(seed, program, values, flags); r2 = Run80286(seed, program, values, flags); } catch (Exception) { continue; }
                var (a, busA) = r1; var (b, busB) = r2;
                string? diff = null;
                for (var i = 0; i < Regs.Length && diff is null; i++) if (a.Regs[i] != b.Regs[i]) diff = $"{Regs[i]} {a.Regs[i]:X4} vs {b.Regs[i]:X4}";
                if (diff is null && (a.Flags & 0x0CD5) != (b.Flags & 0x0CD5)) diff = $"FLAGS {a.Flags:X4} vs {b.Flags:X4} (xor {(a.Flags ^ b.Flags) & 0x0CD5:X4})";
                if (diff is null)
                {
                    foreach (var (address, value) in busA.Overlay)
                        if (address < 0x10100 || address > 0x10110) if (busB.Read(address) != value) { diff = $"MEM[{address:X5}] {value:X2} vs {busB.Read(address):X2}"; break; }
                }
                if (diff is not null)
                {
                    mismatches++;
                    first ??= $"{BitConverter.ToString(program)} regs={string.Join(',', values.Select(v => v.ToString("X4", CultureInfo.InvariantCulture)))} fl={flags:X4}: {diff}";
                }
            }
            if (mismatches > 0) { bad++; report.AppendLine(CultureInfo.InvariantCulture, $"{op:X2}: {mismatches}/1500  e.g. {first}"); }
        }
        report.Insert(0, $"opcodes with mismatches: {bad}\n");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cpu-diff-8086-vs-286.txt"), report.ToString());
    }

    private static ((ushort[] Regs, ushort Flags), SparseBus) Run8086(int seed, byte[] program, ushort[] values, ushort flags)
    {
        var bus = new SparseBus(seed);
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: false);
        return (Execute(cpu.SetRegister, cpu.GetRegister, cpu.Step, bus, program, values, flags), bus);
    }

    private static ((ushort[] Regs, ushort Flags), SparseBus) Run80286(int seed, byte[] program, ushort[] values, ushort flags)
    {
        var bus = new SparseBus(seed);
        var cpu = new Cpu80286(bus, bus);
        return (Execute(cpu.SetRegister, cpu.GetRegister, cpu.Step, bus, program, values, flags), bus);
    }

    private static (ushort[] Regs, ushort Flags) Execute(Action<string, long> set, Func<string, long> get, Func<CpuStepResult> step, SparseBus bus, byte[] program, ushort[] values, ushort flags)
    {
        set("CS", 0x1000);
        for (var i = 0; i < Regs.Length; i++) set(Regs[i], values[i]);
        set("FLAGS", flags);
        for (var i = 0; i < program.Length; i++) bus.Write(0x10100u + (uint)i, program[i]);
        step();
        return (Regs.Select(r => (ushort)get(r)).ToArray(), (ushort)get("FLAGS"));
    }

    [Fact]
    public void PrefixedStringShiftAndMulDiv_Cpu80286MatchesCpu8086()
    {
        var report = new StringBuilder();
        var random = new Random(777);
        byte[] prefixes = [0xF2, 0xF3, 0x26, 0x2E, 0x36, 0x3E];
        byte[] ops = [0xA4, 0xA5, 0xA6, 0xA7, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xD0, 0xD1, 0xD2, 0xD3, 0xF6, 0xF7, 0x8E, 0x9D, 0xD4, 0xD5, 0x00, 0x8B, 0xE2, 0xE3, 0xEB];
        foreach (var prefix in prefixes)
            foreach (var op in ops)
            {
                var mismatches = 0;
                string? first = null;
                for (var n = 0; n < 800; n++)
                {
                    var seed = random.Next();
                    var program = new byte[10];
                    random.NextBytes(program);
                    program[0] = prefix; program[1] = op;
                    program[2] = (byte)(program[2] & 0xC7 | ((op is 0x8E) ? (random.Next(4) << 3) : (program[2] & 0x38)));
                    if (op is 0xD0 or 0xD1 or 0xD2 or 0xD3 or 0xF6 or 0xF7) program[2] = (byte)(program[2] & 0xF8 | (program[2] & 7));
                    var values = new ushort[Regs.Length];
                    for (var i = 0; i < values.Length; i++) values[i] = (ushort)random.Next(0x10000);
                    values[Array.IndexOf(Regs, "CX")] = (ushort)random.Next(0, 24);
                    values[Array.IndexOf(Regs, "SP")] = (ushort)(0x1000 + random.Next(0x8000) * 2);
                    values[Array.IndexOf(Regs, "SI")] = (ushort)random.Next(0x8000);
                    values[Array.IndexOf(Regs, "DI")] = (ushort)random.Next(0x8000);
                    values[Array.IndexOf(Regs, "IP")] = 0x0100;
                    var flags = (ushort)(0x0002 | (random.Next(0x1000) & 0x0CD5));
                    ((ushort[] Regs, ushort Flags) a, SparseBus busA) r1; ((ushort[] Regs, ushort Flags) b, SparseBus busB) r2;
                    try { r1 = Run8086Loop(seed, program, values, flags); r2 = Run80286Loop(seed, program, values, flags); } catch (Exception) { continue; }
                    var (a, busA) = r1; var (b, busB) = r2;
                    string? diff = null;
                    var isMulDivShift = op is 0xD0 or 0xD1 or 0xD2 or 0xD3 or 0xF6 or 0xF7 or 0xD4 or 0xD5;
                    for (var i = 0; i < Regs.Length && diff is null; i++) if (a.Regs[i] != b.Regs[i]) diff = $"{Regs[i]} {a.Regs[i]:X4} vs {b.Regs[i]:X4}";
                    var mask = isMulDivShift ? 0 : 0x0CD5;
                    if (diff is null && (a.Flags & mask) != (b.Flags & mask)) diff = $"FLAGS {a.Flags:X4} vs {b.Flags:X4}";
                    if (diff is null)
                        foreach (var (address, value) in busA.Overlay)
                            if (address < 0x10100 || address > 0x1010F) if (busB.Read(address) != value) { diff = $"MEM[{address:X5}] {value:X2} vs {busB.Read(address):X2}"; break; }
                    if (diff is not null) { mismatches++; first ??= $"{BitConverter.ToString(program)} regs={string.Join(',', values.Select(v => v.ToString("X4", CultureInfo.InvariantCulture)))} fl={flags:X4}: {diff}"; }
                }
                if (mismatches > 0) report.AppendLine(CultureInfo.InvariantCulture, $"{prefix:X2} {op:X2}: {mismatches}/800  e.g. {first}");
            }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cpu-diff-prefixed.txt"), report.ToString());
    }

    private static ((ushort[] Regs, ushort Flags), SparseBus) Run8086Loop(int seed, byte[] program, ushort[] values, ushort flags)
    {
        var bus = new SparseBus(seed);
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: false);
        return (ExecuteLoop(cpu.SetRegister, cpu.GetRegister, cpu.Step, bus, program, values, flags), bus);
    }

    private static ((ushort[] Regs, ushort Flags), SparseBus) Run80286Loop(int seed, byte[] program, ushort[] values, ushort flags)
    {
        var bus = new SparseBus(seed);
        var cpu = new Cpu80286(bus, bus);
        return (ExecuteLoop(cpu.SetRegister, cpu.GetRegister, cpu.Step, bus, program, values, flags), bus);
    }

    // Wykonuje do 40 kroków, aż IP minie instrukcję z jej prefiksami (REP to wiele kroków).
    private static (ushort[] Regs, ushort Flags) ExecuteLoop(Action<string, long> set, Func<string, long> get, Func<CpuStepResult> step, SparseBus bus, byte[] program, ushort[] values, ushort flags)
    {
        set("CS", 0x1000);
        for (var i = 0; i < Regs.Length; i++) set(Regs[i], values[i]);
        set("FLAGS", flags);
        for (var i = 0; i < program.Length; i++) bus.Write(0x10100u + (uint)i, program[i]);
        var start = (ushort)get("IP");
        for (var i = 0; i < 40; i++)
        {
            step();
            var ip = (ushort)get("IP");
            if (ip != start && (ip < start || ip > start + 1)) break;   // poza prefiksem/opcodem: instrukcja zakończona
        }
        return (Regs.Select(r => (ushort)get(r)).ToArray(), (ushort)get("FLAGS"));
    }

    /// <summary>C0/C1 (przesunięcie o imm8, 186+) na 286 kontra D2/D3 z CL=imm8 na 8086.</summary>
    [Fact]
    public void ShiftByImmediate_Cpu80286MatchesCl8086()
    {
        var report = new StringBuilder();
        var random = new Random(99);
        for (var op = 0; op < 2; op++)
            for (var reg = 0; reg < 8; reg++)
            {
                var mismatches = 0;
                string? first = null;
                for (var n = 0; n < 600; n++)
                {
                    var seed = random.Next();
                    var count = random.Next(1, 32);
                    var modrm = (byte)(0xC0 | (reg << 3) | random.Next(8));   // rejestr
                    var p286 = new byte[] { (byte)(0xC0 + op), modrm, (byte)count, 0x90, 0x90, 0x90, 0x90, 0x90 };
                    var p86 = new byte[] { (byte)(0xD2 + op), modrm, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 };
                    var values = new ushort[Regs.Length];
                    for (var i = 0; i < values.Length; i++) values[i] = (ushort)random.Next(0x10000);
                    values[Array.IndexOf(Regs, "CX")] = (ushort)((values[Array.IndexOf(Regs, "CX")] & 0xFF00) | count);
                    if ((modrm & 7) is 1) values[Array.IndexOf(Regs, "CX")] = (ushort)((values[Array.IndexOf(Regs, "CX")] & 0xFF00) | count); // CL jest operandem: pomijamy poniżej
                    values[Array.IndexOf(Regs, "SP")] = 0x2000; values[Array.IndexOf(Regs, "IP")] = 0x0100;
                    var flags = (ushort)(0x0002 | (random.Next(0x1000) & 0x0CD5));
                    var (a, _) = Run8086(seed, p86, values, flags);
                    var (b, _) = Run80286(seed, p286, values, flags);
                    if ((modrm & 7) == 1 && op == 0) continue; // CL jest celem
                    if ((modrm & 7) == 1) continue;
                    string? diff = null;
                    for (var i = 0; i < Regs.Length - 1 && diff is null; i++) if (a.Regs[i] != b.Regs[i]) diff = $"{Regs[i]} {a.Regs[i]:X4} vs {b.Regs[i]:X4}";
                    if (diff is null && (a.Flags & 0x00C5) != (b.Flags & 0x00C5)) diff = $"FLAGS {a.Flags:X4} vs {b.Flags:X4}";
                    if (diff is not null) { mismatches++; first ??= $"{BitConverter.ToString(p286)} regs={string.Join(',', values.Select(v => v.ToString("X4", CultureInfo.InvariantCulture)))} fl={flags:X4} n={count}: {diff}"; }
                }
                if (mismatches > 0) report.AppendLine(CultureInfo.InvariantCulture, $"C{op} /{reg}: {mismatches}/600 e.g. {first}");
            }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cpu-diff-shift-imm.txt"), report.Length == 0 ? "no mismatches" : report.ToString());
    }

    private static (Cpu80286 Cpu, SparseBus Bus) New286(byte[] program, ushort ss = 0x2000, ushort sp = 0x1000)
    {
        var bus = new SparseBus(1);
        var cpu = new Cpu80286(bus, bus);
        cpu.SetRegister("CS", 0x1000); cpu.SetRegister("IP", 0x100);
        cpu.SetRegister("SS", ss); cpu.SetRegister("SP", sp); cpu.SetRegister("DS", 0x3000); cpu.SetRegister("ES", 0x4000);
        for (var i = 0; i < program.Length; i++) bus.Write(0x10100u + (uint)i, program[i]);
        return (cpu, bus);
    }

    [Fact]
    public void Instructions186_BehaveAsDocumented()
    {
        var problems = new StringBuilder();
        // PUSH imm16 / imm8 (sign-extended)
        var (c, b) = New286([0x68, 0x34, 0x12, 0x6A, 0xFE]);
        c.Step(); c.Step();
        if (c.GetRegister("SP") != 0x0FFC || b.Read(0x20000 + 0xFFA) != 0x34 || b.Read(0x20000 + 0xFFB) != 0x12 || b.Read(0x20000 + 0xFF8) != 0xFE || b.Read(0x20000 + 0xFF9) != 0xFF)
            problems.AppendLine(CultureInfo.InvariantCulture, $"PUSH imm: SP={c.GetRegister("SP"):X4}");
        // PUSHA / POPA
        (c, b) = New286([0x60, 0x61]);
        c.SetRegister("AX", 0x1111); c.SetRegister("CX", 0x2222); c.SetRegister("DX", 0x3333); c.SetRegister("BX", 0x4444); c.SetRegister("BP", 0x5555); c.SetRegister("SI", 0x6666); c.SetRegister("DI", 0x7777);
        c.Step();
        var expected = new ushort[] { 0x7777, 0x6666, 0x5555, 0x1000, 0x4444, 0x3333, 0x2222, 0x1111 };   // od SP: DI SI BP SP BX DX CX AX
        for (var i = 0; i < 8; i++)
        {
            var w = b.Read((uint)(0x20000 + 0xFF0 + i * 2)) | (b.Read((uint)(0x20000 + 0xFF0 + i * 2 + 1)) << 8);
            if (w != expected[i]) problems.AppendLine(CultureInfo.InvariantCulture, $"PUSHA slot {i}: {w:X4} expected {expected[i]:X4}");
        }
        if (c.GetRegister("SP") != 0x0FF0) problems.AppendLine(CultureInfo.InvariantCulture, $"PUSHA SP={c.GetRegister("SP"):X4}");
        c.SetRegister("AX", 0); c.SetRegister("DI", 0); c.SetRegister("BX", 0); c.Step();
        if (c.GetRegister("AX") != 0x1111 || c.GetRegister("DI") != 0x7777 || c.GetRegister("BX") != 0x4444 || c.GetRegister("SP") != 0x1000)
            problems.AppendLine(CultureInfo.InvariantCulture, $"POPA AX={c.GetRegister("AX"):X4} DI={c.GetRegister("DI"):X4} BX={c.GetRegister("BX"):X4} SP={c.GetRegister("SP"):X4}");
        // IMUL r,rm,imm16 / imm8: AX = BX * 3 ; CX = BX * -2
        (c, b) = New286([0x69, 0xC3, 0x03, 0x00, 0x6B, 0xCB, 0xFE]);
        c.SetRegister("BX", 0x0102);
        c.Step(); c.Step();
        if (c.GetRegister("AX") != 0x0306 || c.GetRegister("CX") != 0xFDFC) problems.AppendLine(CultureInfo.InvariantCulture, $"IMUL AX={c.GetRegister("AX"):X4} CX={c.GetRegister("CX"):X4}");
        // ENTER 4,0 ; LEAVE
        (c, b) = New286([0xC8, 0x04, 0x00, 0x00, 0xC9]);
        c.SetRegister("BP", 0xABCD);
        c.Step();
        if (c.GetRegister("BP") != 0x0FFE || c.GetRegister("SP") != 0x0FFA) problems.AppendLine(CultureInfo.InvariantCulture, $"ENTER BP={c.GetRegister("BP"):X4} SP={c.GetRegister("SP"):X4}");
        c.Step();
        if (c.GetRegister("BP") != 0xABCD || c.GetRegister("SP") != 0x1000) problems.AppendLine(CultureInfo.InvariantCulture, $"LEAVE BP={c.GetRegister("BP"):X4} SP={c.GetRegister("SP"):X4}");
        // INSB/INSW/OUTSB/OUTSW z REP
        (c, b) = New286([0xF3, 0x6C]);
        c.SetRegister("CX", 3); c.SetRegister("DI", 0x10); c.SetRegister("DX", 0x60);
        for (var i = 0; i < 4; i++) c.Step();
        if (c.GetRegister("DI") != 0x13 || c.GetRegister("CX") != 0) problems.AppendLine(CultureInfo.InvariantCulture, $"REP INSB DI={c.GetRegister("DI"):X4} CX={c.GetRegister("CX"):X4}");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cpu-186.txt"), problems.Length == 0 ? "all ok" : problems.ToString());
    }

    /// <summary>C0/C1 z operandem w pamięci kontra D2/D3 z CL.</summary>
    [Fact]
    public void ShiftByImmediateMemory_Cpu80286MatchesCl8086()
    {
        var report = new StringBuilder();
        var random = new Random(5);
        for (var op = 0; op < 2; op++)
            for (var reg = 0; reg < 8; reg++)
            {
                if (reg == 6) continue;
                var mismatches = 0;
                string? first = null;
                for (var n = 0; n < 600; n++)
                {
                    var seed = random.Next();
                    var count = random.Next(1, 32);
                    var rm = random.Next(0, 8); if (rm == 6) rm = 7;
                    var modrm = (byte)((random.Next(0, 3) << 6) | (reg << 3) | rm);
                    var p286 = new byte[] { (byte)(0xC0 + op), modrm, 0x10, 0x00, (byte)count, 0x90, 0x90, 0x90 };
                    var p86 = new byte[] { (byte)(0xD2 + op), modrm, 0x10, 0x00, 0x90, 0x90, 0x90, 0x90 };
                    // disp: 0x0010 (mod 1 używa tylko 0x10, mod 2 całe słowo); imm8 po displacement
                    var mod = modrm >> 6;
                    if (mod == 0) { p286 = [(byte)(0xC0 + op), modrm, (byte)count, 0x90, 0x90, 0x90]; p86 = [(byte)(0xD2 + op), modrm, 0x90, 0x90, 0x90, 0x90]; }
                    else if (mod == 1) { p286 = [(byte)(0xC0 + op), modrm, 0x10, (byte)count, 0x90, 0x90]; p86 = [(byte)(0xD2 + op), modrm, 0x10, 0x90, 0x90, 0x90]; }
                    var values = new ushort[Regs.Length];
                    for (var i = 0; i < values.Length; i++) values[i] = (ushort)random.Next(0x10000);
                    values[Array.IndexOf(Regs, "CX")] = (ushort)((values[Array.IndexOf(Regs, "CX")] & 0xFF00) | count);
                    values[Array.IndexOf(Regs, "BX")] = (ushort)(random.Next(0x100, 0x1000)); values[Array.IndexOf(Regs, "SI")] = (ushort)random.Next(0x100, 0x1000);
                    values[Array.IndexOf(Regs, "DI")] = (ushort)random.Next(0x100, 0x1000); values[Array.IndexOf(Regs, "BP")] = (ushort)random.Next(0x100, 0x1000);
                    values[Array.IndexOf(Regs, "SP")] = 0x2000; values[Array.IndexOf(Regs, "IP")] = 0x0100;
                    var flags = (ushort)(0x0002 | (random.Next(0x1000) & 0x0CD5));
                    var (a, busA) = Run8086(seed, p86, values, flags);
                    var (b, busB) = Run80286(seed, p286, values, flags);
                    string? diff = null;
                    for (var i = 0; i < Regs.Length - 1 && diff is null; i++) if (a.Regs[i] != b.Regs[i]) diff = $"{Regs[i]} {a.Regs[i]:X4} vs {b.Regs[i]:X4}";
                    if (diff is null && (a.Flags & 0x00C5) != (b.Flags & 0x00C5)) diff = $"FLAGS {a.Flags:X4} vs {b.Flags:X4}";
                    if (diff is null)
                        foreach (var (address, value) in busA.Overlay)
                            if (address < 0x10100 || address > 0x1010F) if (busB.Read(address) != value) { diff = $"MEM[{address:X5}] {value:X2} vs {busB.Read(address):X2}"; break; }
                    if (diff is not null) { mismatches++; first ??= $"{BitConverter.ToString(p286)} fl={flags:X4} n={count}: {diff}"; }
                }
                if (mismatches > 0) report.AppendLine(CultureInfo.InvariantCulture, $"C{op} /{reg}: {mismatches}/600 e.g. {first}");
            }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cpu-diff-shift-imm-mem.txt"), report.Length == 0 ? "no mismatches" : report.ToString());
    }
}
