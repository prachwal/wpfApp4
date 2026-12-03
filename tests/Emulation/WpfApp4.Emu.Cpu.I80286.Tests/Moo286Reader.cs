using System.IO.Compression;
using System.Text;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

internal static class Moo286Reader
{
    private static readonly string[] RegisterNames = ["AX", "BX", "CX", "DX", "CS", "SS", "DS", "ES", "SP", "BP", "SI", "DI", "IP", "FLAGS"];

    public static IReadOnlyList<Moo286Vector> ReadSamples(string path, int sampleCount, Random random)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var contents = new MemoryStream();
        gzip.CopyTo(contents);
        contents.Position = 0;
        using var reader = new BinaryReader(contents, Encoding.ASCII, leaveOpen: true);
        var header = ReadChunk(reader);
        if (header.Type != "MOO " || header.Length < 12)
            throw new InvalidDataException($"Nieprawidłowy nagłówek MOO w {path}.");

        var versionMajor = reader.ReadByte();
        var versionMinor = reader.ReadByte();
        reader.ReadUInt16();
        var testCount = reader.ReadUInt32();
        reader.BaseStream.Position = header.End;
        if (versionMajor != 1 || versionMinor > 1)
            throw new InvalidDataException($"Nieobsługiwana wersja MOO {versionMajor}.{versionMinor} w {path}.");

        var selected = sampleCount == int.MaxValue
            ? null
            : SelectIndices(testCount, sampleCount, random);
        var globalMasks = new Dictionary<int, ushort>();
        var vectors = new List<Moo286Vector>(selected?.Count ?? (int)testCount);
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var chunk = ReadChunk(reader);
            if (chunk.Type == "RMSK")
                ReadRegisterValues(reader, chunk.End, globalMasks);
            else if (chunk.Type == "TEST")
            {
                var index = reader.ReadUInt32();
                if (selected is null || selected.Contains(index))
                    vectors.Add(ReadTest(reader, chunk.End, index, globalMasks));
            }
            reader.BaseStream.Position = chunk.End;
        }

        return vectors;
    }

    private static Moo286Vector ReadTest(BinaryReader reader, long end, uint index, IReadOnlyDictionary<int, ushort> globalMasks)
    {
        var name = $"test {index}";
        var bytes = Array.Empty<byte>();
        var initial = new Moo286State();
        var final = new Moo286State();
        uint? exceptionFlagsAddress = null;
        string? hash = null;

        while (reader.BaseStream.Position < end)
        {
            var chunk = ReadChunk(reader);
            switch (chunk.Type)
            {
                case "NAME":
                    var nameLength = reader.ReadUInt32();
                    name = Encoding.ASCII.GetString(reader.ReadBytes(checked((int)nameLength)));
                    break;
                case "BYTS":
                    var byteCount = reader.ReadUInt32();
                    bytes = reader.ReadBytes(checked((int)byteCount));
                    break;
                case "INIT": ReadState(reader, chunk.End, initial); break;
                case "FINA": ReadState(reader, chunk.End, final); break;
                case "HASH":
                    hash = Convert.ToHexString(reader.ReadBytes(checked((int)chunk.Length))).ToLowerInvariant();
                    break;
                case "EXCP":
                    _ = reader.ReadByte();
                    exceptionFlagsAddress = reader.ReadUInt32();
                    break;
            }
            reader.BaseStream.Position = chunk.End;
        }

        return new Moo286Vector(index, name, bytes, initial, final, new Dictionary<int, ushort>(globalMasks), exceptionFlagsAddress, hash);
    }

    private static void ReadState(BinaryReader reader, long end, Moo286State state)
    {
        while (reader.BaseStream.Position < end)
        {
            var chunk = ReadChunk(reader);
            switch (chunk.Type)
            {
                case "REGS": ReadRegisterValues(reader, chunk.End, state.Registers); break;
                case "RMSK": ReadRegisterValues(reader, chunk.End, state.Masks); break;
                case "RAM ":
                    var count = reader.ReadUInt32();
                    for (var i = 0u; i < count; i++) state.Memory[reader.ReadUInt32()] = reader.ReadByte();
                    break;
            }
            reader.BaseStream.Position = chunk.End;
        }
    }

    private static void ReadRegisterValues(BinaryReader reader, long end, Dictionary<int, ushort> values)
    {
        var registers = reader.ReadUInt16();
        for (var register = 0; register < RegisterNames.Length; register++)
            if ((registers & (1 << register)) != 0)
                values[register] = reader.ReadUInt16();
        reader.BaseStream.Position = end;
    }

    private static HashSet<uint> SelectIndices(uint total, int count, Random random)
    {
        var selected = new HashSet<uint>();
        var target = Math.Min(total, (uint)count);
        while (selected.Count < target) selected.Add((uint)random.Next(checked((int)total)));
        return selected;
    }

    private static MooChunk ReadChunk(BinaryReader reader)
    {
        var typeBytes = reader.ReadBytes(4);
        if (typeBytes.Length != 4) throw new EndOfStreamException("Nieoczekiwany koniec pliku MOO.");
        var length = reader.ReadUInt32();
        var end = checked(reader.BaseStream.Position + length);
        if (end > reader.BaseStream.Length) throw new InvalidDataException("Chunk MOO wychodzi poza koniec pliku.");
        return new MooChunk(Encoding.ASCII.GetString(typeBytes), length, end);
    }

    private readonly record struct MooChunk(string Type, uint Length, long End);
}

internal sealed class Moo286State
{
    public Dictionary<int, ushort> Registers { get; } = [];
    public Dictionary<int, ushort> Masks { get; } = [];
    public Dictionary<uint, byte> Memory { get; } = [];
}

internal sealed record Moo286Vector(
    uint Index,
    string Name,
    byte[] Bytes,
    Moo286State Initial,
    Moo286State Final,
    IReadOnlyDictionary<int, ushort> GlobalMasks,
    uint? ExceptionFlagsAddress,
    string? Hash = null);
