using System.IO.Compression;
using System.Text;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

internal static class Moo386Reader
{
    public static IReadOnlyList<Moo386Vector> ReadSamples(string path, int sampleCount, Random random, IReadOnlySet<string> revokedHashes, out int revokedCount)
    {
        revokedCount = 0;
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var contents = new MemoryStream();
        gzip.CopyTo(contents);
        contents.Position = 0;
        using var reader = new BinaryReader(contents, Encoding.ASCII, leaveOpen: true);
        var header = ReadChunk(reader);
        if (header.Type != "MOO " || header.Length < 12)
            throw new InvalidDataException($"Nieprawidłowy nagłówek MOO w {path}.");

        var major = reader.ReadByte();
        var minor = reader.ReadByte();
        reader.ReadUInt16();
        var testCount = reader.ReadUInt32();
        var cpuId = header.Length >= 16 ? Encoding.ASCII.GetString(reader.ReadBytes(4)) : null;
        reader.BaseStream.Position = header.End;
        if (major != 1 || minor != 1)
            throw new InvalidDataException($"Oczekiwano MOO 1.1, znaleziono {major}.{minor} w {path}.");
        if (cpuId is not null && cpuId != "386E")
            throw new InvalidDataException($"Oczekiwano wektorów 386EX (386E), znaleziono '{cpuId}' w {path}.");

        var selected = sampleCount == int.MaxValue ? null : SelectIndices(testCount, sampleCount, random);
        var globalMasks = new Dictionary<int, uint>();
        var vectors = new List<Moo386Vector>(selected?.Count ?? checked((int)testCount));
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var chunk = ReadChunk(reader);
            if (chunk.Type is "RMSK" or "RM32")
                ReadRegisterValues(reader, chunk.End, globalMasks, chunk.Type == "RM32");
            else if (chunk.Type == "TEST")
            {
                var index = reader.ReadUInt32();
                if (selected is null || selected.Contains(index))
                {
                    var vector = ReadTest(reader, chunk.End, index, globalMasks);
                    if (vector.Hash is { } hash && revokedHashes.Contains(hash)) revokedCount++;
                    else vectors.Add(vector);
                }
            }
            reader.BaseStream.Position = chunk.End;
        }

        var expectedCount = selected?.Count ?? checked((int)testCount);
        if (vectors.Count + revokedCount != expectedCount)
            throw new InvalidDataException($"MOO vector count mismatch in {path}: expected {expectedCount}, got {vectors.Count + revokedCount}.");
        return vectors;
    }

    private static Moo386Vector ReadTest(BinaryReader reader, long end, uint index, IReadOnlyDictionary<int, uint> globalMasks)
    {
        var name = $"test {index}";
        var bytes = Array.Empty<byte>();
        var initial = new Moo386State();
        var final = new Moo386State();
        string? hash = null;
        byte? exceptionNumber = null;
        uint? exceptionFlagsAddress = null;
        while (reader.BaseStream.Position < end)
        {
            var chunk = ReadChunk(reader);
            switch (chunk.Type)
            {
                case "NAME":
                    name = Encoding.ASCII.GetString(reader.ReadBytes(checked((int)reader.ReadUInt32())));
                    break;
                case "BYTS":
                    bytes = reader.ReadBytes(checked((int)reader.ReadUInt32()));
                    break;
                case "INIT": ReadState(reader, chunk.End, initial); break;
                case "FINA": ReadState(reader, chunk.End, final); break;
                case "HASH": hash = Convert.ToHexString(reader.ReadBytes(checked((int)chunk.Length))).ToLowerInvariant(); break;
                case "EXCP":
                    exceptionNumber = reader.ReadByte();
                    exceptionFlagsAddress = reader.ReadUInt32();
                    break;
            }
            reader.BaseStream.Position = chunk.End;
        }
        return new Moo386Vector(index, name, bytes, initial, final, new Dictionary<int, uint>(globalMasks), hash, exceptionNumber, exceptionFlagsAddress);
    }

    private static void ReadState(BinaryReader reader, long end, Moo386State state)
    {
        while (reader.BaseStream.Position < end)
        {
            var chunk = ReadChunk(reader);
            switch (chunk.Type)
            {
                case "REGS": ReadRegisterValues(reader, chunk.End, state.Registers, is32Bit: false); break;
                case "RG32": ReadRegisterValues(reader, chunk.End, state.Registers, is32Bit: true); break;
                case "RMSK": ReadRegisterValues(reader, chunk.End, state.Masks, is32Bit: false); break;
                case "RM32": ReadRegisterValues(reader, chunk.End, state.Masks, is32Bit: true); break;
                case "RAM ":
                    var count = reader.ReadUInt32();
                    for (var i = 0u; i < count; i++) state.Memory[reader.ReadUInt32()] = reader.ReadByte();
                    break;
            }
            reader.BaseStream.Position = chunk.End;
        }
    }

    private static void ReadRegisterValues(BinaryReader reader, long end, Dictionary<int, uint> values, bool is32Bit)
    {
        var bits = is32Bit ? reader.ReadUInt32() : reader.ReadUInt16();
        var count = is32Bit ? 20 : 14;
        for (var register = 0; register < count; register++)
            if ((bits & (1u << register)) != 0)
                values[is32Bit ? register + 14 : register] = is32Bit ? reader.ReadUInt32() : reader.ReadUInt16();
        reader.BaseStream.Position = end;
    }

    private static HashSet<uint> SelectIndices(uint total, int count, Random random)
    {
        var target = Math.Min(total, (uint)count);
        var selected = new HashSet<uint>();
        while (selected.Count < target) selected.Add((uint)random.Next(checked((int)total)));
        return selected;
    }

    private static MooChunk ReadChunk(BinaryReader reader)
    {
        var type = reader.ReadBytes(4);
        if (type.Length != 4) throw new EndOfStreamException("Nieoczekiwany koniec pliku MOO.");
        var length = reader.ReadUInt32();
        var end = checked(reader.BaseStream.Position + length);
        if (end > reader.BaseStream.Length) throw new InvalidDataException("Chunk MOO wychodzi poza koniec pliku.");
        return new MooChunk(Encoding.ASCII.GetString(type), length, end);
    }

    private readonly record struct MooChunk(string Type, uint Length, long End);
}

internal sealed class Moo386State
{
    public Dictionary<int, uint> Registers { get; } = [];
    public Dictionary<int, uint> Masks { get; } = [];
    public Dictionary<uint, byte> Memory { get; } = [];
}

internal sealed record Moo386Vector(
    uint Index,
    string Name,
    byte[] Bytes,
    Moo386State Initial,
    Moo386State Final,
    IReadOnlyDictionary<int, uint> GlobalMasks,
    string? Hash = null,
    byte? ExceptionNumber = null,
    uint? ExceptionFlagsAddress = null);
