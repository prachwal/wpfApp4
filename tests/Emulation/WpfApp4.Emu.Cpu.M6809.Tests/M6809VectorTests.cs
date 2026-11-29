using System.IO.Compression;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M6809;

namespace WpfApp4.Emu.Cpu.M6809.Tests;

[Trait("Category", "Conformance")]
public sealed class M6809VectorTests
{
    private static readonly string[] RegisterNames = ["PC", "S", "U", "X", "Y", "DP", "A", "B", "CC"];

    [Theory]
    [InlineData("86.moo.gz", 1000)]
    [InlineData("8b.moo.gz", 1000)]
    [InlineData("9b.moo.gz", 1000)]
    [InlineData("ab.moo.gz", 868)]
    [InlineData("bb.moo.gz", 1000)]
    [InlineData("c3.moo.gz", 1000)]
    [InlineData("cc.moo.gz", 1000)]
    [InlineData("7e.moo.gz", 1000)]
    [InlineData("10_83.moo.gz", 1000)]
    [InlineData("10_8e.moo.gz", 1000)]
    [InlineData("10_ce.moo.gz", 1000)]
    [InlineData("11_83.moo.gz", 1000)]
    [InlineData("34.moo.gz", 1000)]
    [InlineData("35.moo.gz", 1000)]
    [InlineData("36.moo.gz", 1000)]
    [InlineData("37.moo.gz", 1000)]
    [InlineData("3b.moo.gz", 1000)]
    [InlineData("3d.moo.gz", 1000)]
    [InlineData("1e.moo.gz", 0)]
    [InlineData("1f.moo.gz", 0)]
    [InlineData("00.moo.gz", 1000)]
    [InlineData("4f.moo.gz", 1000)]
    [InlineData("19.moo.gz", 1000)]
    [InlineData("30.moo.gz", 0)]
    [InlineData("16.moo.gz", 1000)]
    [InlineData("17.moo.gz", 1000)]
    [InlineData("39.moo.gz", 1000)]
    [InlineData("3a.moo.gz", 1000)]
    public void Instruction_ShouldMatchEveryMameOracleVector(string vectorFile, int expectedCount)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Vectors", vectorFile));
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new BinaryReader(gzip);
        Assert.Equal("MOO ", ReadFourCc(reader));
        var headerLength = reader.ReadInt32();
        reader.ReadBytes(headerLength);

        var bus = new TestBus();
        var cpu = new Cpu6809(bus);
        var count = 0;
        while (ReadVector(reader) is { } vector)
        {
            if (vector.Bytes.Length > 1 && IsIndexedOpcode(vector.Bytes[0]) && !IsValidIndexedPostbyte(vector.Bytes[1]))
                continue;
            if (vector.Bytes.Length > 1 && vector.Bytes[0] is 0x1E or 0x1F && !IsValidTransferPostbyte(vector.Bytes[1]))
                continue;
            Array.Clear(bus.Memory);
            foreach (var (address, value) in vector.InitialRam) bus.Memory[address] = value;
            SetRegisters(cpu, vector.InitialRegisters);

            var result = cpu.Step();

            Assert.True(vector.Cycles == result.Cycles, $"{vector.Name}: expected {vector.Cycles} cycles, got {result.Cycles}");
            AssertRegisters(cpu, vector.FinalRegisters, vector.Name);
            foreach (var (address, value) in vector.FinalRam)
                Assert.True(bus.Memory[address] == value, $"{vector.Name}: RAM[{address:X4}] expected {value:X2}, got {bus.Memory[address]:X2}");
            count++;
        }

        if (expectedCount > 0) Assert.Equal(expectedCount, count);
        else Assert.True(count > 0);
    }

    internal static Vector? ReadVector(BinaryReader file)
    {
        var idBytes = file.ReadBytes(4);
        if (idBytes.Length == 0) return null;
        var id = Encoding.ASCII.GetString(idBytes);
        Assert.Equal("TEST", id);
        var length = file.ReadInt32();
        using var payload = new BinaryReader(new MemoryStream(file.ReadBytes(length)));
        var index = payload.ReadInt32();
        var name = string.Empty;
        byte[] bytes = [];
        ushort[] initialRegisters = [];
        ushort[] finalRegisters = [];
        Dictionary<ushort, byte> initialRam = [];
        Dictionary<ushort, byte> finalRam = [];
        var cycles = 0;
        while (payload.BaseStream.Position < payload.BaseStream.Length)
        {
            var chunkId = ReadFourCc(payload);
            if (chunkId is "INIT" or "FINA")
            {
                var stateLength = payload.ReadInt32();
                using var statePayload = new BinaryReader(new MemoryStream(payload.ReadBytes(stateLength)));
                var state = ReadState(statePayload);
                if (chunkId == "INIT") (initialRegisters, initialRam) = state;
                else (finalRegisters, finalRam) = state;
                continue;
            }
            var chunkLength = payload.ReadInt32();
            var chunk = payload.ReadBytes(chunkLength);
            using var child = new BinaryReader(new MemoryStream(chunk));
            switch (chunkId)
            {
                case "NAME":
                    name = Encoding.ASCII.GetString(child.ReadBytes(child.ReadInt32()));
                    break;
                case "BYTS":
                    bytes = child.ReadBytes(child.ReadInt32());
                    break;
                case "CYCL":
                    cycles = child.ReadInt32();
                    break;
            }
        }
        return new Vector(name.Length == 0 ? $"86 {index:X4}" : name, bytes, initialRegisters, finalRegisters, initialRam, finalRam, cycles);
    }

    private static (ushort[] Registers, Dictionary<ushort, byte> Ram) ReadState(BinaryReader state)
    {
        ushort[] registers = [];
        Dictionary<ushort, byte> ram = [];
        for (var stateIndex = 0; stateIndex < 2; stateIndex++)
        {
            var id = ReadFourCc(state);
            var length = state.ReadInt32();
            var payload = state.ReadBytes(length);
            using var chunk = new BinaryReader(new MemoryStream(payload));
            if (id == "REGS")
            {
                var mask = chunk.ReadUInt16();
                registers = new ushort[RegisterNames.Length];
                for (var i = 0; i < registers.Length; i++)
                    if ((mask & (1 << i)) != 0) registers[i] = chunk.ReadUInt16();
            }
            else if (id == "RAM ")
            {
                var count = chunk.ReadInt32();
                for (var i = 0; i < count; i++) ram[(ushort)chunk.ReadUInt32()] = chunk.ReadByte();
            }
        }
        return (registers, ram);
    }

    private static void SetRegisters(Cpu6809 cpu, ushort[] registers)
    {
        for (var i = 0; i < RegisterNames.Length; i++) cpu.SetRegister(RegisterNames[i], registers[i]);
    }

    private static void AssertRegisters(Cpu6809 cpu, ushort[] expected, string name)
    {
        for (var i = 0; i < RegisterNames.Length; i++)
            Assert.True(cpu.GetRegister(RegisterNames[i]) == expected[i], $"{name}: {RegisterNames[i]} expected {expected[i]:X4}, got {cpu.GetRegister(RegisterNames[i]):X4}");
    }

    internal static string ReadFourCc(BinaryReader reader) => Encoding.ASCII.GetString(reader.ReadBytes(4));

    internal static bool IsIndexedOpcode(byte opcode) => opcode is >= 0x30 and <= 0x33 or >= 0x60 and <= 0x6F or >= 0xA0 and <= 0xAF or >= 0xE0 and <= 0xEF;

    internal static bool IsValidIndexedPostbyte(byte postbyte)
    {
        if ((postbyte & 0x80) == 0) return true;
        var mode = postbyte & 15;
        var indirect = (postbyte & 0x10) != 0;
        return mode is not (7 or 10 or 14) && (mode != 15 || indirect) && (!indirect || mode is not (0 or 2));
    }

    internal static bool IsValidTransferPostbyte(byte postbyte)
    {
        var source = postbyte >> 4;
        var destination = postbyte & 15;
        var sourceValid = source <= 5 || source is >= 8 and <= 11;
        var destinationValid = destination <= 5 || destination is >= 8 and <= 11;
        if (!sourceValid || !destinationValid) return false;
        var sourceIs8Bit = source is >= 8 and <= 11;
        var destinationIs8Bit = destination is >= 8 and <= 11;
        return sourceIs8Bit == destinationIs8Bit;
    }

    internal sealed record Vector(string Name, byte[] Bytes, ushort[] InitialRegisters, ushort[] FinalRegisters,
        Dictionary<ushort, byte> InitialRam, Dictionary<ushort, byte> FinalRam, int Cycles);

    private sealed class TestBus : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];
        public byte Read(uint address) => Memory[(ushort)address];
        public void Write(uint address, byte value) => Memory[(ushort)address] = value;
    }
}
