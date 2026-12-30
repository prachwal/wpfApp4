using System.Reflection;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

[Trait("Category", "Conformance")]
public sealed class SingleStep68000Tests
{
    private static readonly FieldInfo IrField = typeof(Cpu68000).GetField("_ird", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo IrcField = typeof(Cpu68000).GetField("_irc", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo SrField = typeof(Cpu68000).GetField("_sr", BindingFlags.Instance | BindingFlags.NonPublic)!;

    [SingleStep68000Fact]
    public void FullCorpus_ShouldMatchFinalStateAndCycles()
    {
        var root = Sst68000Vectors.Locate();
        Assert.NotNull(root);
        var files = Directory.EnumerateFiles(root!, "*.json.bin", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        var fileFilter = Environment.GetEnvironmentVariable("WPFAPP_SST68K_FILE");
        var vectorFilterText = Environment.GetEnvironmentVariable("WPFAPP_SST68K_VECTOR");
        var vectorFilter = int.TryParse(vectorFilterText, out var selectedVector) ? selectedVector : -1;
        if (!string.IsNullOrWhiteSpace(fileFilter))
            files = files.Where(file => string.Equals(Path.GetFileName(file), fileFilter, StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.NotEmpty(files);

        var total = 0;
        var badVectors = 0;
        var examples = new List<string>();
        var summaries = new List<string>();
        foreach (var file in files)
        {
            var fileVectors = 0;
            var fileFailures = 0;
            using var stream = File.OpenRead(file);
            using var reader = new BinaryReader(stream);
            Assert.Equal(0x1A3F5D71u, reader.ReadUInt32());
            var vectorCount = reader.ReadUInt32();
            for (var i = 0; i < vectorCount; i++)
            {
                _ = reader.ReadUInt32();
                Assert.Equal(0xABC12367u, reader.ReadUInt32());
                var name = ReadName(reader);
                var initial = ReadState(reader);
                var expected = ReadState(reader);
                var transactions = ReadTransactions(reader);
                if (vectorFilter >= 0 && i != vectorFilter) continue;
                var vectorMismatches = 0;
                var compareTrace = string.Equals(Environment.GetEnvironmentVariable("WPFAPP_SST68K_TRACE"), "1", StringComparison.Ordinal);
                try
                {
                    var bus = new VectorBus(initial, initial.Registers[18]);
                    var cpu = new Cpu68000(bus) { EnableTraceException = false };
                    bus.FinishBootstrap();
                    LoadRegisters(cpu, initial);
                    if (vectorFilter == i)
                    {
                        var eaRegister = (ushort)initial.Prefetch[0] & 7;
                        var eaAddress = initial.Registers[8 + eaRegister] & 0x00FF_FFFF;
                        var opcode = (ushort)initial.Prefetch[0];
                        var sourceRegister = opcode & 7;
                        var destinationRegister = (opcode >> 9) & 7;
                        var destinationMode = (opcode >> 6) & 7;
                        var destinationAddress = initial.Registers[8 + destinationRegister] & 0x00FF_FFFF;
                        examples.Add($"{Path.GetFileName(file)}[{i}] initial SR={initial.Registers[17]:X4} PC={initial.Registers[18]:X8} IRD={initial.Prefetch[0]:X4} IRC={initial.Prefetch[1]:X4} A7={((initial.Registers[17] & 0x2000) != 0 ? initial.Registers[16] : initial.Registers[15]):X8} USP={initial.Registers[15]:X8} SSP={initial.Registers[16]:X8} EA={eaAddress:X6} word={(bus.Peek(eaAddress) << 8) | bus.Peek(eaAddress + 1):X4} D{sourceRegister}={initial.Registers[sourceRegister]:X8} destination={destinationMode}:{destinationRegister} @{destinationAddress:X6}");
                        examples.Add($"RAM initial=[{string.Join(';', initial.Ram.Select(value => $"{value.Address:X6}:{value.Value:X4}"))}] expected=[{string.Join(';', expected.Ram.Select(value => $"{value.Address:X6}:{value.Value:X4}"))}] reads=[{string.Join(';', transactions.Accesses.Where(value => value.Kind == 2).Select(value => $"{value.Address:X6}:{value.Data:X4}"))}]");
                    }
                    Check(cpu.ProgramCounter == ((initial.Registers[18] - 4) & 0x00FF_FFFF), name, $"initial PC expected={(initial.Registers[18] - 4) & 0x00FF_FFFF:X6} actual={cpu.ProgramCounter:X6}", ref vectorMismatches, examples);
                    var step = cpu.Step();
                    if (vectorFilter == i && (Path.GetFileName(file).StartsWith("DIVU", StringComparison.Ordinal) || Path.GetFileName(file).StartsWith("DIVS", StringComparison.Ordinal)))
                    {
                        var register = (ushort)initial.Prefetch[0] >> 9 & 7;
                        examples.Add($"DIV initial D{register}={initial.Registers[register]:X8} expected D{register}={expected.Registers[register]:X8} actual D{register}={cpu.GetRegister($"D{register}"):X8} expected SR={expected.Registers[17]:X4} actual SR={cpu.GetRegister("SR"):X4} reads={string.Join(';', transactions.Accesses.Where(access => access.Kind == 2).Select(access => $"{access.Address:X6}:{access.Data:X4}"))}");
                    }

                for (var register = 0; register < 8; register++)
                    Check(cpu.GetRegister($"D{register}") == expected.Registers[register], name, $"D{register} expected={expected.Registers[register]:X8} actual={cpu.GetRegister($"D{register}"):X8}", ref vectorMismatches, examples);
                for (var register = 0; register < 7; register++)
                    Check(cpu.GetRegister($"A{register}") == expected.Registers[8 + register], name, $"A{register} expected={expected.Registers[8 + register]:X8} actual={cpu.GetRegister($"A{register}"):X8}", ref vectorMismatches, examples);
                Check(cpu.GetRegister("USP") == expected.Registers[15], name, $"USP expected={expected.Registers[15]:X8} actual={cpu.GetRegister("USP"):X8}", ref vectorMismatches, examples);
                Check(cpu.GetRegister("SSP") == expected.Registers[16], name, $"SSP expected={expected.Registers[16]:X8} actual={cpu.GetRegister("SSP"):X8}", ref vectorMismatches, examples);
                Check(cpu.GetRegister("SR") == (expected.Registers[17] & 0xA71F), name, $"SR expected={expected.Registers[17] & 0xA71F:X4} actual={cpu.GetRegister("SR"):X4}", ref vectorMismatches, examples);
                var expectedPc = (expected.Registers[18] - (cpu.Halted ? 0u : 4u)) & 0x00FF_FFFF;
                Check(cpu.ProgramCounter == expectedPc, name, $"PC expected={expectedPc:X6} actual={cpu.ProgramCounter:X6}", ref vectorMismatches, examples);
                Check((ushort)IrField.GetValue(cpu)! == (ushort)expected.Prefetch[0], name, $"IRD expected={(ushort)expected.Prefetch[0]:X4} actual={(ushort)IrField.GetValue(cpu)!:X4}", ref vectorMismatches, examples);
                Check((ushort)IrcField.GetValue(cpu)! == (ushort)expected.Prefetch[1], name, $"IRC expected={(ushort)expected.Prefetch[1]:X4} actual={(ushort)IrcField.GetValue(cpu)!:X4}", ref vectorMismatches, examples);
                Check(step.Cycles == transactions.Cycles, name, $"cycles expected={transactions.Cycles} actual={step.Cycles}", ref vectorMismatches, examples);
                if (compareTrace) CompareTransactions(name, transactions.Accesses, bus.Accesses, ref vectorMismatches, examples);
                var expectedRam = initial.Ram.ToDictionary(pair => pair.Address, pair => pair.Value);
                foreach (var (address, value) in expected.Ram) expectedRam[address] = value;
                foreach (var address in expectedRam.Keys.Concat(bus.Writes.Select(address => address & 0x00FF_FFFE)).Distinct())
                {
                    var expectedValue = expectedRam.GetValueOrDefault(address);
                    var actual = (ushort)((bus.Peek(address) << 8) | bus.Peek(address + 1));
                    Check(actual == expectedValue, name, $"RAM[{address:X6}] expected={expectedValue:X4} actual={actual:X4}", ref vectorMismatches, examples);
                }
                }
                catch (Exception exception)
                {
                    Check(false, name, $"threw {exception.GetType().Name}: {exception.Message}", ref vectorMismatches, examples);
                }

                total++;
                fileVectors++;
                if (vectorMismatches > 0) { badVectors++; fileFailures++; }
            }
            Assert.Equal(stream.Length, stream.Position);
            summaries.Add($"{Path.GetFileName(file)}: {fileVectors - fileFailures}/{fileVectors} vectors passed");
        }

        Assert.True(total > 0, "The configured corpus has no vectors.");
        if (string.IsNullOrWhiteSpace(fileFilter) && vectorFilter < 0)
        {
            Assert.Equal(127, files.Length);
            Assert.Equal(317_500, total);
        }
        Assert.True(badVectors == 0, $"{badVectors} of {total} vectors differ.{Environment.NewLine}{string.Join(Environment.NewLine, summaries)}{Environment.NewLine}{string.Join(Environment.NewLine, examples)}");
    }

    private static void LoadRegisters(Cpu68000 cpu, VectorState state)
    {
        for (var i = 0; i < 8; i++) cpu.SetRegister($"D{i}", state.Registers[i]);
        for (var i = 0; i < 7; i++) cpu.SetRegister($"A{i}", state.Registers[8 + i]);
        cpu.SetRegister("USP", state.Registers[15]);
        cpu.SetRegister("SSP", state.Registers[16]);
        cpu.SetRegister("SR", state.Registers[17]);
        SrField.SetValue(cpu, (ushort)state.Registers[17]);
    }

    private static VectorState ReadState(BinaryReader reader)
    {
        _ = reader.ReadUInt32();
        Assert.Equal(0x01234567u, reader.ReadUInt32());
        var registers = new uint[19];
        for (var i = 0; i < registers.Length; i++) registers[i] = reader.ReadUInt32();
        var prefetch = new[] { reader.ReadUInt32(), reader.ReadUInt32() };
        var ramCount = reader.ReadUInt32();
        var ram = new (uint Address, ushort Value)[ramCount];
        for (var i = 0; i < ram.Length; i++)
        {
            var address = reader.ReadUInt32();
            var value = reader.ReadUInt16();
            Assert.True(address < 0x01000000);
            ram[i] = (address, value);
        }
        return new VectorState(registers, prefetch, ram);
    }

    private static VectorTransactions ReadTransactions(BinaryReader reader)
    {
        _ = reader.ReadUInt32();
        Assert.Equal(0x456789ABu, reader.ReadUInt32());
        var cycles = reader.ReadUInt32();
        var count = reader.ReadUInt32();
        var accesses = new List<VectorTransaction>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var kind = reader.ReadByte();
            var duration = reader.ReadUInt32();
            if (kind == 0) { accesses.Add(new VectorTransaction(kind, duration, 0, 0, 0, false, false)); continue; }
            var functionCode = reader.ReadUInt32();
            var address = reader.ReadUInt32();
            var data = reader.ReadUInt32();
            var uds = reader.ReadUInt32() != 0;
            var lds = reader.ReadUInt32() != 0;
            accesses.Add(new VectorTransaction(kind, duration, functionCode, address, data, uds, lds));
        }
        return new VectorTransactions(checked((int)cycles), accesses.ToArray());
    }

    private static string ReadName(BinaryReader reader)
    {
        _ = reader.ReadUInt32();
        Assert.Equal(0x89ABCDEFu, reader.ReadUInt32());
        var length = reader.ReadUInt32();
        return Encoding.UTF8.GetString(reader.ReadBytes(checked((int)length)));
    }

    private static void Check(bool success, string name, string detail, ref int mismatchCount, List<string> examples)
    {
        if (success) return;
        mismatchCount++;
        if (examples.Count < 50) examples.Add($"{name}: {detail}");
    }

    private static void CompareTransactions(string name, VectorTransaction[] expected, IReadOnlyList<VectorTransaction> actual, ref int mismatchCount, List<string> examples)
    {
        var expectedAccesses = expected.Where(transaction => transaction.Kind is 1 or 2).ToArray();
        var actualAccesses = actual.ToArray();
        var shared = Math.Min(expectedAccesses.Length, actualAccesses.Length);
        for (var index = 0; index < shared; index++)
        {
            var left = expectedAccesses[index];
            var right = actualAccesses[index];
            Check(left.Kind == right.Kind && left.FunctionCode == right.FunctionCode && left.Address == right.Address && left.Data == right.Data && left.Uds == right.Uds && left.Lds == right.Lds,
                name, $"bus[{index}] expected={left} actual={right}", ref mismatchCount, examples);
        }
        Check(expectedAccesses.Length == actualAccesses.Length, name, $"bus access count expected={expectedAccesses.Length} actual={actualAccesses.Length}", ref mismatchCount, examples);
    }

    private sealed record VectorState(uint[] Registers, uint[] Prefetch, (uint Address, ushort Value)[] Ram);
    private sealed record VectorTransactions(int Cycles, VectorTransaction[] Accesses);
    private sealed record VectorTransaction(byte Kind, uint Cycles, uint FunctionCode, uint Address, uint Data, bool Uds, bool Lds);

    private sealed class VectorBus : IM68kBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        private readonly uint _initialPc;
        private readonly ushort _prefetch0;
        private readonly ushort _prefetch1;
        private readonly HashSet<uint> _writes = [];
        private readonly List<VectorTransaction> _accesses = [];
        private bool _bootstrap = true;

        public VectorBus(VectorState initial, uint pc)
        {
            _initialPc = (pc - 4) & 0x00FF_FFFF;
            _prefetch0 = (ushort)initial.Prefetch[0];
            _prefetch1 = (ushort)initial.Prefetch[1];
            foreach (var (address, value) in initial.Ram)
            {
                Write(address, (byte)(value >> 8));
                Write(address + 1, (byte)value);
            }
        }

        public byte Read(uint address)
        {
            address &= 0x00FF_FFFF;
            if (_bootstrap)
            {
                if (address < 4) return (byte)(0x1000u >> (24 - (int)(address * 8)));
                if (address < 8) return (byte)(_initialPc >> (24 - (int)((address - 4) * 8)));
                if (address >= _initialPc && address < _initialPc + 2) return (byte)(_prefetch0 >> (address == _initialPc ? 8 : 0));
                if (address >= _initialPc + 2 && address < _initialPc + 4) return (byte)(_prefetch1 >> (address == _initialPc + 2 ? 8 : 0));
            }
            return _memory.GetValueOrDefault(address);
        }

        public void Write(uint address, byte value)
        {
            address &= 0x00FF_FFFF;
            _memory[address] = value;
            if (!_bootstrap) _writes.Add(address);
        }
        public byte ReadByte(uint address, M68kFunctionCode functionCode)
        {
            var value = Read(address);
            Record(2, (uint)functionCode, address, (address & 1) == 0 ? (uint)value << 8 : value, (address & 1) == 0, (address & 1) != 0);
            return value;
        }
        public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
        {
            Record(1, (uint)functionCode, address, (address & 1) == 0 ? (uint)value << 8 : value, (address & 1) == 0, (address & 1) != 0);
            Write(address, value);
        }
        public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
        {
            var value = (ushort)((Read(address) << 8) | Read(address + 1));
            Record(2, (uint)functionCode, address, value, true, true);
            return value;
        }
        public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
        {
            Record(1, (uint)functionCode, address, value, true, true);
            Write(address, (byte)(value >> 8));
            Write(address + 1, (byte)value);
        }
        public IReadOnlyList<VectorTransaction> Accesses => _accesses;
        public byte Peek(uint address) => _memory.GetValueOrDefault(address & 0x00FF_FFFF);
        public IReadOnlyCollection<uint> Writes => _writes;
        private void Record(byte kind, uint functionCode, uint address, uint data, bool uds, bool lds)
        {
            if (!_bootstrap) _accesses.Add(new VectorTransaction(kind, 0, functionCode, address & 0x00FF_FFFE, data, uds, lds));
        }
        public void FinishBootstrap() => _bootstrap = false;
    }

    private sealed class SingleStep68000FactAttribute : FactAttribute
    {
        public SingleStep68000FactAttribute()
        {
            if (Sst68000Vectors.Locate() is null)
                Skip = "Brak wektorów SingleStepTests M68000: ustaw WPFAPP_SST68K na katalog z plikami *.json.bin.";
        }
    }
}

internal static class Sst68000Vectors
{
    public static string? Locate()
    {
        var configured = Environment.GetEnvironmentVariable("WPFAPP_SST68K");
        return !string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured) ? configured : null;
    }
}
