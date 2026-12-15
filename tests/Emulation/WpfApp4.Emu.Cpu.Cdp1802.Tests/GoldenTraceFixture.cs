using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Parsed golden-trace fixture with strict metadata validation.</summary>
internal sealed class GoldenTraceFixture
{
    private GoldenTraceFixture(
        int version,
        GoldenTraceSource source,
        string model,
        GoldenTraceProfile profile,
        GoldenTraceProgram program,
        GoldenTraceExpected expected,
        IReadOnlyList<GoldenTraceCycle> cycles)
    {
        Version = version;
        Source = source;
        Model = model;
        Profile = profile;
        Program = program;
        Expected = expected;
        Cycles = cycles;
    }

    /// <summary>Gets the fixture schema version.</summary>
    public int Version { get; }

    /// <summary>Gets the declared fixture provenance.</summary>
    public GoldenTraceSource Source { get; }

    /// <summary>Gets the processor model the fixture was authored against.</summary>
    public string Model { get; }

    /// <summary>Gets the initialization profile the trace was captured with.</summary>
    public GoldenTraceProfile Profile { get; }

    /// <summary>Gets the program image and its starting state.</summary>
    public GoldenTraceProgram Program { get; }

    /// <summary>Gets the expected final state and run outcome.</summary>
    public GoldenTraceExpected Expected { get; }

    /// <summary>Gets the expected machine-cycle trace.</summary>
    public IReadOnlyList<GoldenTraceCycle> Cycles { get; }

    /// <summary>Parses and validates a fixture, collecting every problem in <paramref name="errors"/>.</summary>
    /// <param name="json">The fixture document.</param>
    /// <param name="errors">The error sink; non-empty when the fixture is rejected.</param>
    /// <returns>The parsed fixture, or <see langword="null"/> when any error was recorded.</returns>
    public static GoldenTraceFixture? Parse(string json, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            errors.Add($"invalid JSON: {exception.Message}");
            return null;
        }

        if (node is not JsonObject root)
        {
            errors.Add("fixture root must be an object");
            return null;
        }

        RejectUnknownKeys(
            root,
            "root",
            errors,
            "version",
            "source",
            "model",
            "profile",
            "program",
            "expected",
            "expectedCycles");

        var version = RequireInteger(root, "version", "version", errors);
        if (version is not null && version != GoldenTraceFixtureValidator.SupportedVersion)
        {
            errors.Add($"unsupported version {version}");
        }

        var sourceNode = RequireObject(Property(root, "source", "source", errors), "source", errors);
        var source = ParseSource(sourceNode, errors);

        var model = RequireText(root, "model", "model", errors);
        if (model is not null && !string.Equals(model, Cpu.ModelName, StringComparison.Ordinal))
        {
            errors.Add($"model must be '{Cpu.ModelName}'");
        }

        var profile = ParseProfile(RequireText(root, "profile", "profile", errors), source?.ProfileNote, errors);

        var programNode = RequireObject(Property(root, "program", "program", errors), "program", errors);
        var program = ParseProgram(programNode, errors);

        var expectedNode = RequireObject(Property(root, "expected", "expected", errors), "expected", errors);
        var expected = ParseExpected(expectedNode, errors);

        var cycles = ParseCycles(Property(root, "expectedCycles", "expectedCycles", errors), errors);

        if (version is null
            || source is null
            || model is null
            || profile is null
            || program is null
            || expected is null
            || cycles is null)
        {
            return null;
        }

        ValidateCrossFields(profile, program, expected, cycles, errors);
        return errors.Count == 0
            ? new GoldenTraceFixture(checked((int)version.Value), source, model, profile, program, expected, cycles)
            : null;
    }

    private static GoldenTraceSource? ParseSource(JsonObject? source, List<string> errors)
    {
        if (source is null)
        {
            return null;
        }

        RejectUnknownKeys(
            source,
            "source",
            errors,
            "kind",
            "note",
            "trust",
            "reference",
            "revision",
            "license",
            "profileNote");

        var kind = RequireText(source, "kind", "source.kind", errors);
        var note = RequireText(source, "note", "source.note", errors);
        var trust = RequireText(source, "trust", "source.trust", errors);
        var reference = RequireText(source, "reference", "source.reference", errors);
        var revision = OptionalText(source, "revision", "source.revision", errors);
        var license = OptionalText(source, "license", "source.license", errors);
        var profileNote = OptionalText(source, "profileNote", "source.profileNote", errors);

        if (kind is not null && kind is not ("hand-authored" or "external"))
        {
            errors.Add("source.kind must be 'hand-authored' or 'external'");
        }

        if (kind is not null
            && !string.Equals(kind, "hand-authored", StringComparison.Ordinal)
            && (revision is null || license is null))
        {
            errors.Add("source.revision and source.license are required for external fixtures");
        }

        return kind is null || note is null || trust is null || reference is null
            ? null
            : new GoldenTraceSource(kind, note, trust, reference, revision, license, profileNote);
    }

    private static GoldenTraceProfile? ParseProfile(string? signature, string? profileNote, List<string> errors)
    {
        if (signature is null)
        {
            return null;
        }

        var slash = signature.LastIndexOf('/');
        if (slash <= 0 || !signature.EndsWith('T'))
        {
            errors.Add($"invalid profile '{signature}'");
            return null;
        }

        var clocks = signature[(slash + 1)..^1];
        if (!int.TryParse(clocks, NumberStyles.None, CultureInfo.InvariantCulture, out var initClocks)
            || initClocks <= 0)
        {
            errors.Add($"invalid INIT duration in profile '{signature}'");
            return null;
        }

        var profile = new GoldenTraceProfile(signature[..slash], initClocks);
        var known = new[]
        {
            Cdp1802Profile.Hardware.Signature,
            Cdp1802Profile.MameCompatibility.Signature,
        };
        if (!known.Contains(profile.Signature, StringComparer.Ordinal))
        {
            errors.Add($"profile '{signature}' is not a documented Embersail profile");
            return null;
        }

        if (!string.Equals(profile.Signature, Cdp1802Profile.Hardware.Signature, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(profileNote))
        {
            errors.Add("source.profileNote is required when the fixture uses a non-default INIT profile");
        }

        return profile;
    }

    private static GoldenTraceProgram? ParseProgram(JsonObject? program, List<string> errors)
    {
        if (program is null)
        {
            return null;
        }

        RejectUnknownKeys(program, "program", errors, "origin", "bytes", "registers", "memory", "io");
        var origin = RequireInteger(program, "origin", "program.origin", errors);
        if (origin is < 0 or > ushort.MaxValue)
        {
            errors.Add("program.origin must fit in 16 bits");
            origin = null;
        }

        var bytes = RequireHexBytes(program, "bytes", "program.bytes", errors);
        var registers = OptionalRegisters(program, "registers", "program.registers", errors);
        var memory = OptionalMemory(program, "memory", "program.memory", errors);
        var io = OptionalIo(program, errors);

        return origin is null || bytes is null
            ? null
            : new GoldenTraceProgram((ushort)origin.Value, bytes, registers, memory, io);
    }

    private static GoldenTraceExpected? ParseExpected(JsonObject? expected, List<string> errors)
    {
        if (expected is null)
        {
            return null;
        }

        RejectUnknownKeys(
            expected,
            "expected",
            errors,
            "d",
            "df",
            "q",
            "x",
            "p",
            "ie",
            "r0",
            "registers",
            "memory",
            "totalClocks",
            "idle",
            "runStatus",
            "io");

        var d = RequireHexByte(expected, "d", "expected.d", errors);
        var r0 = RequireHexUInt16(expected, "r0", "expected.r0", errors);
        var totalClocks = RequireInteger(expected, "totalClocks", "expected.totalClocks", errors);
        var df = OptionalBool(expected, "df", "expected.df", errors);
        var q = OptionalBool(expected, "q", "expected.q", errors);
        var ie = OptionalBool(expected, "ie", "expected.ie", errors);
        var idle = RequireBool(expected, "idle", "expected.idle", errors);
        var x = OptionalNibble(expected, "x", "expected.x", errors);
        var p = OptionalNibble(expected, "p", "expected.p", errors);
        if (x is > 0x0F || p is > 0x0F)
        {
            errors.Add("expected.x and expected.p must be 0-F");
        }

        var registers = OptionalRegisters(expected, "registers", "expected.registers", errors);
        var memory = OptionalMemory(expected, "memory", "expected.memory", errors);
        var io = OptionalPorts(expected, "io", "expected.io", errors);
        var runStatus = RequireEnum<StepStatus>(expected, "runStatus", "expected.runStatus", errors);

        if (d is null || r0 is null || totalClocks is null || idle is null || runStatus is null)
        {
            return null;
        }

        return new GoldenTraceExpected(
            d.Value,
            df,
            q,
            x,
            p,
            ie,
            r0.Value,
            registers,
            memory,
            totalClocks.Value,
            idle.Value,
            runStatus.Value,
            io);
    }

    private static List<GoldenTraceCycle>? ParseCycles(JsonNode? node, List<string> errors)
    {
        if (node is not JsonArray array)
        {
            if (node is not null)
            {
                errors.Add("expectedCycles must be an array");
            }

            return null;
        }

        if (array.Count == 0)
        {
            errors.Add("expectedCycles must not be empty");
            return null;
        }

        var cycles = new List<GoldenTraceCycle>();
        for (var index = 0; index < array.Count; index++)
        {
            var path = $"expectedCycles[{index}]";
            if (array[index] is not JsonObject cycle)
            {
                errors.Add($"{path} must be an object");
                continue;
            }

            RejectUnknownKeys(
                cycle,
                path,
                errors,
                "status",
                "cycle",
                "opcode",
                "stage",
                "clocksBefore",
                "clocksAfter",
                "transfers");

            var status = RequireEnum<StepStatus>(cycle, "status", $"{path}.status", errors);
            var machineCycle = RequireEnum<MachineCycle>(cycle, "cycle", $"{path}.cycle", errors);
            var opcode = RequireHexByte(cycle, "opcode", $"{path}.opcode", errors);
            var stage = OptionalNibble(cycle, "stage", $"{path}.stage", errors);
            var before = RequireInteger(cycle, "clocksBefore", $"{path}.clocksBefore", errors);
            var after = RequireInteger(cycle, "clocksAfter", $"{path}.clocksAfter", errors);
            var transfers = ParseTransfers(Property(cycle, "transfers", $"{path}.transfers", errors), path, errors);

            if (status is null
                || machineCycle is null
                || opcode is null
                || before is null
                || after is null
                || transfers is null)
            {
                continue;
            }

            cycles.Add(new GoldenTraceCycle(
                status.Value,
                machineCycle.Value,
                opcode.Value,
                stage,
                before.Value,
                after.Value,
                transfers));
        }

        return cycles.Count == array.Count ? cycles : null;
    }

    private static List<GoldenTraceTransfer>? ParseTransfers(JsonNode? node, string cyclePath, List<string> errors)
    {
        if (node is not JsonArray array)
        {
            if (node is not null)
            {
                errors.Add($"{cyclePath}.transfers must be an array");
            }

            return null;
        }

        var transfers = new List<GoldenTraceTransfer>();
        for (var index = 0; index < array.Count; index++)
        {
            var path = $"{cyclePath}.transfers[{index}]";
            if (array[index] is not JsonObject transfer)
            {
                errors.Add($"{path} must be an object");
                continue;
            }

            RejectUnknownKeys(transfer, path, errors, "kind", "address", "value");
            var kind = RequireEnum<TraceTransferKind>(transfer, "kind", $"{path}.kind", errors);
            var address = RequireHexUInt16(transfer, "address", $"{path}.address", errors);
            var value = RequireHexByte(transfer, "value", $"{path}.value", errors);
            if (kind is null || address is null || value is null)
            {
                continue;
            }

            transfers.Add(new GoldenTraceTransfer(kind.Value, address.Value, value.Value));
        }

        return transfers.Count == array.Count ? transfers : null;
    }

    private static GoldenTraceIo? OptionalIo(JsonObject program, List<string> errors)
    {
        if (!program.TryGetPropertyValue("io", out var node))
        {
            return null;
        }

        if (node is not JsonObject io)
        {
            errors.Add("program.io must be an object");
            return null;
        }

        RejectUnknownKeys(io, "program.io", errors, "inputs");
        if (!io.TryGetPropertyValue("inputs", out var inputsNode))
        {
            errors.Add("missing program.io.inputs");
            return null;
        }

        if (inputsNode is not JsonObject inputs)
        {
            errors.Add("program.io.inputs must be an object");
            return null;
        }

        return new GoldenTraceIo(ParsePortMap(inputs, "program.io.inputs", errors));
    }

    private static SortedDictionary<int, ushort>? OptionalRegisters(
        JsonObject parent,
        string name,
        string path,
        List<string> errors)
    {
        if (!parent.TryGetPropertyValue(name, out var node))
        {
            return null;
        }

        if (node is not JsonObject registers)
        {
            errors.Add($"{path} must be an object");
            return null;
        }

        var parsed = new SortedDictionary<int, ushort>();
        foreach (var entry in registers)
        {
            var itemPath = $"{path}.{entry.Key}";
            if (entry.Key.Length != 1 || !Uri.IsHexDigit(entry.Key[0]))
            {
                errors.Add($"{itemPath} must name a register 0-F");
                continue;
            }

            var index = int.Parse(entry.Key, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (entry.Value is JsonValue value && value.TryGetValue<string>(out var text))
            {
                var register = ParseHexUInt16(text, itemPath, errors);
                if (register is not null)
                {
                    parsed[index] = register.Value;
                }
            }
            else
            {
                errors.Add($"{itemPath} must be a hex string");
            }
        }

        return parsed;
    }

    private static List<GoldenTraceMemory>? OptionalMemory(
        JsonObject parent,
        string name,
        string path,
        List<string> errors)
    {
        return parent.TryGetPropertyValue(name, out var node) ? ParseMemory(node, path, errors) : null;
    }

    private static List<GoldenTraceMemory>? ParseMemory(JsonNode? node, string path, List<string> errors)
    {
        if (node is JsonObject single)
        {
            var cell = ParseMemoryCell(single, path, errors);
            return cell is null ? null : [cell];
        }

        if (node is not JsonArray array)
        {
            errors.Add($"{path} must be an object or an array of objects");
            return null;
        }

        if (array.Count == 0)
        {
            errors.Add($"{path} must not be empty");
            return null;
        }

        var cells = new List<GoldenTraceMemory>();
        for (var index = 0; index < array.Count; index++)
        {
            var itemPath = $"{path}[{index}]";
            if (array[index] is not JsonObject cell)
            {
                errors.Add($"{itemPath} must be an object");
                continue;
            }

            var parsed = ParseMemoryCell(cell, itemPath, errors);
            if (parsed is not null)
            {
                cells.Add(parsed);
            }
        }

        return cells.Count == array.Count ? cells : null;
    }

    private static GoldenTraceMemory? ParseMemoryCell(JsonObject cell, string path, List<string> errors)
    {
        RejectUnknownKeys(cell, path, errors, "addr", "value");
        var address = RequireHexUInt16(cell, "addr", $"{path}.addr", errors);
        var value = RequireHexByte(cell, "value", $"{path}.value", errors);
        return address is null || value is null ? null : new GoldenTraceMemory(address.Value, value.Value);
    }

    private static void ValidateCrossFields(
        GoldenTraceProfile profile,
        GoldenTraceProgram program,
        GoldenTraceExpected expected,
        List<GoldenTraceCycle> cycles,
        List<string> errors)
    {
        if (program.Bytes.Length > ushort.MaxValue - program.Origin + 1)
        {
            errors.Add("program bytes do not fit in the 16-bit address space");
        }

        var declaredRegisters = (program.Registers?.Keys ?? Enumerable.Empty<int>())
            .Concat(expected.Registers?.Keys ?? Enumerable.Empty<int>());
        foreach (var register in declaredRegisters)
        {
            if (register is < 0 or > 15)
            {
                errors.Add($"register {register:X} is out of range");
            }
        }

        var first = cycles[0];
        if (first.Cycle != MachineCycle.Init)
        {
            errors.Add("the first cycle must be Init");
        }

        if (first.ClocksBefore != 0)
        {
            errors.Add("the first cycle must start at clock 0");
        }

        if (first.ClocksAfter - first.ClocksBefore != profile.InitClocks)
        {
            errors.Add(
                $"INIT takes {first.ClocksAfter - first.ClocksBefore} clocks but profile {profile.Signature} declares {profile.InitClocks}");
        }

        long previous = 0;
        for (var index = 0; index < cycles.Count; index++)
        {
            var cycle = cycles[index];
            if (cycle.ClocksBefore != previous)
            {
                errors.Add($"clocksBefore {cycle.ClocksBefore} does not continue from {previous}");
            }

            var delta = cycle.ClocksAfter - cycle.ClocksBefore;
            var zeroAllowed = cycle.Status is StepStatus.Trapped or StepStatus.Paused or StepStatus.Reset;
            if (index > 0 && delta != 8 && !(delta == 0 && zeroAllowed))
            {
                errors.Add(
                    $"cycle at clock {cycle.ClocksBefore} lasts {delta} clocks but {cycle.Status} requires 8");
            }

            previous = cycle.ClocksAfter;
        }

        var last = cycles[^1];
        if (last.Status == StepStatus.Executed)
        {
            var idleBoundary = last.Cycle == MachineCycle.S1 && last.Opcode == 0x00;
            if (!idleBoundary)
            {
                errors.Add("the trace must end at IDL (S1, opcode 00) or with a terminal status");
            }

            if (idleBoundary != expected.Idle)
            {
                errors.Add("expected.idle must match the trace end");
            }
        }

        if (expected.Io is not null && program.Io is null)
        {
            errors.Add("expected.io requires program.io to attach the port bus");
        }

        if (expected.TotalClocks < 0)
        {
            errors.Add("expected.totalClocks must not be negative");
        }

        if (expected.TotalClocks != previous)
        {
            errors.Add("expected.totalClocks does not match the last clocksAfter");
        }
    }

    private static void RejectUnknownKeys(JsonObject obj, string path, List<string> errors, params string[] allowed)
    {
        var allowedSet = new HashSet<string>(allowed, StringComparer.Ordinal);
        foreach (var key in obj.Select(entry => entry.Key))
        {
            if (!allowedSet.Contains(key))
            {
                errors.Add($"unknown {path}.{key}");
            }
        }
    }

    private static JsonNode? Property(JsonObject obj, string name, string path, List<string> errors)
    {
        if (obj.TryGetPropertyValue(name, out var node))
        {
            return node;
        }

        errors.Add($"missing {path}");
        return null;
    }

    private static JsonObject? RequireObject(JsonNode? node, string path, List<string> errors)
    {
        if (node is JsonObject value)
        {
            return value;
        }

        if (node is not null)
        {
            errors.Add($"{path} must be an object");
        }

        return null;
    }

    private static string? RequireText(JsonObject obj, string name, string path, List<string> errors)
    {
        var node = Property(obj, name, path, errors);
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        errors.Add($"{path} must be a non-empty string");
        return null;
    }

    private static string? OptionalText(JsonObject obj, string name, string path, List<string> errors)
    {
        if (!obj.TryGetPropertyValue(name, out var node))
        {
            return null;
        }

        if (node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        errors.Add($"{path} must be a non-empty string");
        return null;
    }

    private static long? RequireInteger(JsonObject obj, string name, string path, List<string> errors)
    {
        var node = Property(obj, name, path, errors);
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value && value.TryGetValue<long>(out var number))
        {
            return number;
        }

        errors.Add($"{path} must be an integer");
        return null;
    }

    private static byte? RequireHexByte(JsonObject obj, string name, string path, List<string> errors)
    {
        var text = RequireText(obj, name, path, errors);
        return text is null ? null : ParseHexByte(text, path, errors);
    }

    private static ushort? RequireHexUInt16(JsonObject obj, string name, string path, List<string> errors)
    {
        var text = RequireText(obj, name, path, errors);
        return text is null ? null : ParseHexUInt16(text, path, errors);
    }

    private static byte? OptionalNibble(JsonObject obj, string name, string path, List<string> errors)
    {
        var text = OptionalText(obj, name, path, errors);
        if (text is null)
        {
            return null;
        }

        if (text.Length == 1 && Uri.IsHexDigit(text[0]))
        {
            return byte.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        errors.Add($"{path} must be a single hex digit");
        return null;
    }

    private static bool? OptionalBool(JsonObject obj, string name, string path, List<string> errors)
    {
        if (!obj.TryGetPropertyValue(name, out var node))
        {
            return null;
        }

        if (node is JsonValue value && value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        errors.Add($"{path} must be a boolean");
        return null;
    }

    private static bool? RequireBool(JsonObject obj, string name, string path, List<string> errors)
    {
        var node = Property(obj, name, path, errors);
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value && value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        errors.Add($"{path} must be a boolean");
        return null;
    }

    private static SortedDictionary<byte, byte>? OptionalPorts(
        JsonObject parent,
        string name,
        string path,
        List<string> errors)
    {
        if (!parent.TryGetPropertyValue(name, out var node))
        {
            return null;
        }

        if (node is not JsonObject ports)
        {
            errors.Add($"{path} must be an object");
            return null;
        }

        return ParsePortMap(ports, path, errors);
    }

    private static SortedDictionary<byte, byte> ParsePortMap(
        JsonObject ports,
        string path,
        List<string> errors)
    {
        var parsed = new SortedDictionary<byte, byte>();
        foreach (var entry in ports)
        {
            var itemPath = $"{path}.{entry.Key}";
            if (!byte.TryParse(entry.Key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port)
                || port is < 1 or > 7)
            {
                errors.Add($"{itemPath} must be a port number 1-7");
                continue;
            }

            if (entry.Value is JsonValue value && value.TryGetValue<string>(out var text))
            {
                var parsedValue = ParseHexByte(text, itemPath, errors);
                if (parsedValue is not null)
                {
                    parsed[port] = parsedValue.Value;
                }
            }
            else
            {
                errors.Add($"{itemPath} must be a hex string");
            }
        }

        return parsed;
    }

    private static T? RequireEnum<T>(JsonObject obj, string name, string path, List<string> errors)
        where T : struct, Enum
    {
        var text = RequireText(obj, name, path, errors);
        if (text is null)
        {
            return null;
        }

        if (Enum.TryParse<T>(text, ignoreCase: false, out var value) && Enum.IsDefined(value))
        {
            return value;
        }

        errors.Add($"{path} '{text}' is not a valid {typeof(T).Name}");
        return null;
    }

    private static byte[]? RequireHexBytes(JsonObject obj, string name, string path, List<string> errors)
    {
        var node = Property(obj, name, path, errors);
        if (node is not JsonArray array)
        {
            if (node is not null)
            {
                errors.Add($"{path} must be an array");
            }

            return null;
        }

        if (array.Count == 0)
        {
            errors.Add($"{path} must not be empty");
            return null;
        }

        var bytes = new List<byte>();
        for (var index = 0; index < array.Count; index++)
        {
            var itemPath = $"{path}[{index}]";
            if (array[index] is JsonValue value && value.TryGetValue<string>(out var text))
            {
                var parsed = ParseHexByte(text, itemPath, errors);
                if (parsed is not null)
                {
                    bytes.Add(parsed.Value);
                }
            }
            else
            {
                errors.Add($"{itemPath} must be a hex string");
            }
        }

        return bytes.Count == array.Count ? [.. bytes] : null;
    }

    private static byte? ParseHexByte(string text, string path, List<string> errors)
    {
        if (text.Length != 2
            || !byte.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            errors.Add($"{path} must be a two-digit hex byte");
            return null;
        }

        return value;
    }

    private static ushort? ParseHexUInt16(string text, string path, List<string> errors)
    {
        if (text.Length != 4
            || !ushort.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            errors.Add($"{path} must be a four-digit hex value");
            return null;
        }

        return value;
    }
}
