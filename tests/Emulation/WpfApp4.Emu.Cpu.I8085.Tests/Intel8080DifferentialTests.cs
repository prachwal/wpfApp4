using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8080;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>Test różnicowy: ten sam losowy program na <see cref="Intel8080Cpu"/> i wzorcowym <see cref="Cpu8080"/>.</summary>
public sealed class Intel8080DifferentialTests
{
    private const int Seeds = 200;
    private const int Instructions = 2000;
    private static readonly string[] RegisterNames = ["A", "B", "C", "D", "E", "H", "L", "SP", "PC", "F"];

    [Fact]
    public void Random_Programs_Match_Reference_Cpu8080()
    {
        for (var seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var program = new byte[Ram.Size];
            random.NextBytes(program);
            for (var i = 0; i < program.Length; i++)
                if (program[i] == 0x76) program[i] = 0x00; // HLT -> NOP, żeby program nie stał

            var pair = new Pair(program, random);
            for (var step = 0; step < Instructions; step++) pair.StepAndCompare(seed, step, interrupts: false);
            pair.CompareMemoryAndPorts(seed);
        }
    }

    [Fact]
    public void Random_Programs_With_Interrupts_And_Hlt_Match_Reference_Cpu8080()
    {
        int serviced = 0, wakes = 0;
        for (var seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(10_000 + seed);
            var program = new byte[Ram.Size];
            random.NextBytes(program);
            // Więcej EI i HLT niż w losowych danych, żeby przerwania i budzenie z HLT zdarzały się często.
            for (var i = 0; i < program.Length; i++)
                switch (random.Next(24))
                {
                    case 0: case 1: program[i] = 0xFB; break;
                    case 2: program[i] = 0x76; break;
                    case 3: program[i] = 0xF3; break;
                }

            var pair = new Pair(program, random);
            for (var step = 0; step < Instructions; step++) pair.StepAndCompare(seed, step, interrupts: true);
            pair.CompareMemoryAndPorts(seed);
            serviced += pair.Serviced;
            wakes += pair.Wakes;
        }

        // Test ma sens tylko wtedy, gdy losowe programy naprawdę wchodzą w przerwania i budzą się z HLT.
        Assert.True(serviced > 300, $"obsłużonych przerwań: {serviced}, wznowień z HLT: {wakes}");
        Assert.True(wakes > 30, $"wznowień z HLT: {wakes}");
    }

    private sealed class Pair
    {
        private readonly Ram _busA, _busB;
        private readonly Ports _portsA = new(), _portsB = new();
        private readonly Intel8080Cpu _cpu;
        private readonly Cpu8080 _reference;
        private readonly Random _random;
        private bool _wasHalted;
        private readonly Queue<string> _trace = new();

        public Pair(byte[] program, Random random)
        {
            _random = random;
            _busA = new Ram(program);
            _busB = new Ram(program);
            _cpu = new Intel8080Cpu(_busA, _portsA);
            _reference = new Cpu8080(_busB, _portsB);
            foreach (var name in RegisterNames)
            {
                if (name == "PC") continue;
                var value = random.Next(0x10000);
                _cpu.SetRegister(name, value);
                _reference.SetRegister(name, value);
            }
        }

        /// <summary>Ile razy przerwanie weszło.</summary>
        public int Serviced { get; private set; }

        /// <summary>Ile razy przerwanie obudziło zatrzymany CPU.</summary>
        public int Wakes { get; private set; }

        public void StepAndCompare(int seed, int step, bool interrupts)
        {
            var pcBefore = _reference.ProgramCounter;
            var eventText = interrupts ? InjectInterruptEvent() : "";
            _trace.Enqueue($"{step}: pc={pcBefore:X4} op={_busB.Memory[pcBefore & (Ram.Size - 1)]:X2} {eventText}");
            if (_trace.Count > 12) _trace.Dequeue();

            var asserted = _cpu.IrqAsserted;
            var expected = _reference.Step();
            var actual = _cpu.Step();
            if (asserted && !_cpu.IrqAsserted)
            {
                Serviced++;
                if (_wasHalted) Wakes++;
            }

            _wasHalted = expected.Halted;

            var where = $"seed {seed} step {step} [{string.Join(" | ", _trace)}]";
            Assert.True(expected.Cycles == actual.Cycles, $"{where}: cykle {actual.Cycles} != {expected.Cycles}");
            Assert.True(expected.Halted == actual.Halted, $"{where}: Step().Halted {actual.Halted} != {expected.Halted}");
            Assert.True(_reference.Halted == _cpu.Halted, $"{where}: Halted {_cpu.Halted} != {_reference.Halted}");
            Assert.True(_reference.TotalCycles == _cpu.TotalCycles, $"{where}: TotalCycles {_cpu.TotalCycles} != {_reference.TotalCycles}");
            foreach (var name in RegisterNames)
                Assert.True(_reference.GetRegister(name) == _cpu.GetRegister(name), $"{where}: {name} {_cpu.GetRegister(name):X} != {_reference.GetRegister(name):X}");
        }

        public void CompareMemoryAndPorts(int seed)
        {
            Assert.True(_busB.Memory.AsSpan().SequenceEqual(_busA.Memory), $"seed {seed}: pamięć różna");
            Assert.True(_portsB.Hash == _portsA.Hash && _portsB.Count == _portsA.Count, $"seed {seed}: ruch na portach różny");
        }

        /// <summary>Identyczne zdarzenie przerwania dla obu rdzeni: poziom IRQ albo wektor z magistrali (RST lub dowolna instrukcja z operandami).</summary>
        private string InjectInterruptEvent()
        {
            var roll = _random.Next(_wasHalted ? 4 : 12);
            if (roll >= 4) return "";
            switch (roll)
            {
                case 0:
                    _cpu.SetIrq(true); _reference.SetIrq(true);
                    return "IRQ+";
                case 1:
                    _cpu.SetIrq(false); _reference.SetIrq(false);
                    return "IRQ-";
                case 2:
                {
                    var opcode = (byte)(0xC7 | (_random.Next(8) << 3));
                    _cpu.RaiseInterrupt(opcode); _reference.RaiseInterrupt(opcode);
                    return $"RST {opcode:X2}";
                }
                default:
                {
                    var opcode = (byte)_random.Next(256);
                    var operands = new byte[_random.Next(4)];
                    _random.NextBytes(operands);
                    _cpu.RaiseInterrupt(opcode, operands); _reference.RaiseInterrupt(opcode, operands);
                    return $"INT {opcode:X2} +{operands.Length}";
                }
            }
        }
    }

    /// <summary>4 KiB RAM odbite w całej przestrzeni 64 KiB: każdy skok i każdy stos trafia w losowy kod.</summary>
    private sealed class Ram : IBus
    {
        public const int Size = 0x1000;

        public Ram(byte[] program) => program.CopyTo(Memory, 0);

        public byte[] Memory { get; } = new byte[Size];

        public byte Read(uint address) => Memory[address & (Size - 1)];

        public void Write(uint address, byte value) => Memory[address & (Size - 1)] = value;
    }

    private sealed class Ports : IPortBus
    {
        public long Hash { get; private set; }

        public int Count { get; private set; }

        public byte In(ushort port) => (byte)(port * 31 + 7);

        public void Out(ushort port, byte value)
        {
            Hash = Hash * 1_000_003 + (port << 8 | value);
            Count++;
        }
    }
}
