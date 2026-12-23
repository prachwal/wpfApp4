using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

// MOO 1.2, as used by SingleStepTests/8086 v2. Unknown chunks are skipped.
internal static class Moo8086Reader
{
    private static readonly string[] Registers =
        ["ax", "bx", "cx", "dx", "cs", "ss", "ds", "es", "sp", "bp", "si", "di", "ip", "flags"];

    internal sealed record State(Dictionary<string, ushort> Registers, Dictionary<string, ushort> Masks,
        Dictionary<uint, byte> Ram, byte[] Queue, bool HasQueue);
    internal sealed record BusStart(int Cycle, string Status, uint Address, byte Bhe);
    internal sealed record Vector(string Name, string? Hash, byte[] Bytes, State Initial, State Final,
        int Cycles, BusStart[] BusStarts);

    internal static HashSet<string> ReadRevocations(IEnumerable<string> lines)
    {
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var value = line.Trim();
            if (value.Length == 0 || value.StartsWith('#')) continue;
            if (value.Length != 40 || !value.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid MOO revocation hash.");
            hashes.Add(value);
        }
        return hashes;
    }

    internal static IReadOnlyList<Vector> Read(string path)
    {
        using var file = File.OpenRead(path);
        return Read(file);
    }

    internal static IReadOnlyList<Vector> Read(Stream compressed)
    {
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
        using var buffer = new MemoryStream();
        gzip.CopyTo(buffer);
        var data = buffer.ToArray();
        var offset = 0;
        var header = Chunk(data, ref offset, out var tag);
        if (tag != "MOO " || header.Length < 12 || header[0] != 1 || header[1] != 2 ||
            Encoding.ASCII.GetString(header.Slice(8, 4)) != "8086")
            throw new InvalidDataException("Expected 8086 MOO version 1.2.");

        var count = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(4, 4));
        var vectors = new List<Vector>();
        while (offset < data.Length)
        {
            var chunk = Chunk(data, ref offset, out tag);
            if (tag != "TEST") continue;
            if (chunk.Length < 4) throw new InvalidDataException("Truncated TEST.");
            var pos = 4;
            string? name = null;
            string? hash = null;
            byte[]? bytes = null;
            State? initial = null, final = null;
            var cycles = 0;
            BusStart[]? starts = null;
            while (pos < chunk.Length)
            {
                var sub = Chunk(chunk, ref pos, out var subtag);
                switch (subtag)
                {
                    case "NAME": name = Encoding.UTF8.GetString(CountedBytes(sub)); break;
                    case "HASH":
                        if (sub.Length != 20) throw new InvalidDataException("Invalid test hash.");
                        hash = Convert.ToHexString(sub);
                        break;
                    case "BYTS": bytes = CountedBytes(sub).ToArray(); break;
                    case "INIT": initial = ReadState(sub); break;
                    case "FINA": final = ReadState(sub); break;
                    case "CYCL": (cycles, starts) = ReadCycles(sub); break;
                }
            }
            if (name is null || bytes is null || initial is null || final is null || starts is null)
                throw new InvalidDataException("Incomplete TEST.");
            vectors.Add(new(name, hash, bytes, initial, final, cycles, starts));
        }
        if (vectors.Count != count) throw new InvalidDataException("MOO test count mismatch.");
        return vectors;
    }

    private static State ReadState(ReadOnlySpan<byte> data)
    {
        var regs = new Dictionary<string, ushort>();
        var masks = new Dictionary<string, ushort>();
        var ram = new Dictionary<uint, byte>();
        byte[] queue = [];
        var hasQueue = false;
        var pos = 0;
        while (pos < data.Length)
        {
            var sub = Chunk(data, ref pos, out var tag);
            switch (tag)
            {
                case "REGS": ReadRegisters(sub, regs); break;
                case "RMSK": ReadRegisters(sub, masks); break;
                case "QUEU": queue = CountedBytes(sub).ToArray(); hasQueue = true; break;
                case "RAM ":
                    if (sub.Length < 4 || (sub.Length - 4) % 5 != 0 ||
                        U32(sub) != (sub.Length - 4) / 5)
                        throw new InvalidDataException("Invalid RAM chunk.");
                    for (var i = 4; i < sub.Length; i += 5) ram[U32(sub.Slice(i, 4))] = sub[i + 4];
                    break;
            }
        }
        return new(regs, masks, ram, queue, hasQueue);
    }

    private static void ReadRegisters(ReadOnlySpan<byte> data, Dictionary<string, ushort> result)
    {
        if (data.Length < 2) throw new InvalidDataException("Invalid register chunk.");
        var mask = BinaryPrimitives.ReadUInt16LittleEndian(data);
        var pos = 2;
        for (var i = 0; i < Registers.Length; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            if (pos + 2 > data.Length) throw new InvalidDataException("Truncated register.");
            result[Registers[i]] = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
            pos += 2;
        }
        if (pos != data.Length) throw new InvalidDataException("Invalid register length.");
    }

    private static (int, BusStart[]) ReadCycles(ReadOnlySpan<byte> data)
    {
        const int size = 15;
        if (data.Length < 4 || (data.Length - 4) % size != 0 || U32(data) != (data.Length - 4) / size)
            throw new InvalidDataException("Invalid cycle chunk.");
        var count = (data.Length - 4) / size;
        var starts = new List<BusStart>();
        for (var i = 0; i < count; i++)
        {
            var cycle = data.Slice(4 + i * size, size);
            var status = cycle[11] switch { 4 => "CODE", 5 => "MEMR", 6 => "MEMW", _ => null };
            if (cycle[12] == 1 && status is not null)
                starts.Add(new(i, status, U32(cycle.Slice(1, 4)), cycle[8]));
        }
        return (count, starts.ToArray());
    }

    private static ReadOnlySpan<byte> CountedBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || U32(data) != data.Length - 4)
            throw new InvalidDataException("Invalid counted byte array.");
        return data[4..];
    }

    private static uint U32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32LittleEndian(data);

    private static ReadOnlySpan<byte> Chunk(ReadOnlySpan<byte> data, ref int offset, out string tag)
    {
        if (offset > data.Length - 8) throw new InvalidDataException("Truncated chunk header.");
        tag = Encoding.ASCII.GetString(data.Slice(offset, 4));
        var length = U32(data.Slice(offset + 4, 4));
        offset += 8;
        if (length > data.Length - offset) throw new InvalidDataException("Truncated chunk data.");
        var chunk = data.Slice(offset, (int)length);
        offset += (int)length;
        return chunk;
    }
}
