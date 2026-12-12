using FluentAssertions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Tests.Cpu.Mos6502;

/// <summary>
/// Which instruction boundary takes an interrupt, as a function of the cycle in which the line goes active.
/// The NMOS 6502/6510 polls the interrupt lines at the end of the second-to-last cycle of every instruction
/// (NESdev wiki "CPU interrupts"; MOS Hardware Manual §3.4). A line that goes active in the last cycle of an
/// instruction is therefore served only after the next instruction.
/// Convention: <c>SetIrq(true)</c> / <c>RaiseNmi()</c> is called before tick <c>k</c> (1 = opcode fetch) and means "the line is
/// active when cycle <c>k</c> ends"; a device that changes the line in its tick after CPU cycle <c>k-1</c> does exactly that.
/// Plan: <c>docs/emulation/plans/2026-12-10-cpu6510-interrupt-timing.md</c> (stage 1).
/// </summary>
public sealed class InterruptPollingTests
{
    private const ushort Start = 0x0200;
    private const int WarmUp = 1; // length of the NOP in front of the instruction under test
    private const ushort IrqHandler = 0x0500;
    private const ushort NmiHandler = 0x0600;

    public static TheoryData<string, byte[], int> Instructions => new()
    {
        { "NOP", [0xEA], 2 },
        { "LDA #", [0xA9, 0x01], 2 },
        { "PHA", [0x48], 3 },
        { "LDA abs", [0xAD, 0x00, 0x03], 4 },
        { "INC zp", [0xE6, 0x10], 5 },
        { "ASL abs", [0x0E, 0x00, 0x03], 6 },
        { "ASL abs,X", [0x1E, 0x00, 0x03], 7 },
    };

    [Theory]
    [MemberData(nameof(Instructions))]
    public void IrqIsServedAtTheBoundaryAfterThePollInTheSecondToLastCycle(string name, byte[] instruction, int cycles)
    {
        var wrong = new List<string>();
        for (int tick = 1; tick <= cycles + 3; tick++)
        {
            ushort returnAddress = RunUntilEntry(instruction, tick, nmi: false);
            ushort expected = ExpectedReturn(instruction.Length, cycles, tick);
            if (returnAddress != expected)
                wrong.Add($"cycle {tick}: served after +{returnAddress - Start - WarmUp}, expected +{expected - Start - WarmUp}");
        }

        string.Join("; ", wrong).Should().BeEmpty($"{name}: line change at each cycle of a {cycles}-cycle instruction");
    }

    // The NMI edge detector is polled in the same cycle as IRQ. The exact offset of the edge against the poll is the one
    // thing the plan calibrates against Lorenz nmi/cia2ta and the VICE irqnmi dump (stage 2), so a failure here that
    // differs from the IRQ theory by one cycle is a finding, not a typo.
    [Theory]
    [MemberData(nameof(Instructions))]
    public void NmiIsServedAtTheBoundaryAfterThePollInTheSecondToLastCycle(string name, byte[] instruction, int cycles)
    {
        var wrong = new List<string>();
        for (int tick = 1; tick <= cycles + 3; tick++)
        {
            ushort returnAddress = RunUntilEntry(instruction, tick, nmi: true);
            ushort expected = ExpectedReturn(instruction.Length, cycles, tick);
            if (returnAddress != expected)
                wrong.Add($"cycle {tick}: served after +{returnAddress - Start - WarmUp}, expected +{expected - Start - WarmUp}");
        }

        string.Join("; ", wrong).Should().BeEmpty($"{name}: line change at each cycle of a {cycles}-cycle instruction");
    }

    // A taken branch to the same page polls with the lines as they were at the end of its first cycle, so a line that goes
    // active in cycle 2 is served only after the instruction that follows (Lorenz nmi and irq, opcode $10, recorded on a real C64).
    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(false, 2, 1)]
    [InlineData(false, 3, 1)]
    [InlineData(true, 1, 0)]
    [InlineData(true, 2, 1)]
    [InlineData(true, 3, 1)]
    public void TakenSamePageBranchPollsWithTheLinesOfItsFirstCycle(bool nmi, int tick, int extraNops)
    {
        // BNE +0 (Z is clear after reset), then NOPs: the branch takes 3 cycles and lands on the next byte.
        ushort returnAddress = RunUntilEntry([0xD0, 0x00], tick, nmi);

        returnAddress.Should().Be((ushort)(Start + WarmUp + 2 + extraNops), $"{(nmi ? "NMI" : "IRQ")} active from cycle {tick}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SnapshotTakenMidInstructionServesTheInterruptAtTheSameBoundary(bool oldFormat)
    {
        // ASL abs,X (7 cycles) after the warm-up NOP; the line goes active at its cycle 3 and the snapshot is taken at each
        // later cycle. A snapshot in the current format must serve at the boundary the original does. One from before the
        // poll history existed (no PollHistory property) must still load and serve, at the same boundary or one earlier.
        for (int tick = 3; tick <= 9; tick++)
        {
            var original = RunTo(tick, out Bus bus);
            var snapshot = original.Capture();
            if (oldFormat)
                snapshot = snapshot with { State = StripPollHistory(snapshot.State) };

            var copyBus = new Bus([0xEA, 0x1E, 0x00, 0x03, .. Enumerable.Repeat((byte)0xEA, 8)]);
            var copy = new Cpu6502(copyBus);
            copy.Restore(snapshot);

            ushort expected = ReturnAddressOf(original, bus);
            ushort actual = ReturnAddressOf(copy, copyBus);

            if (oldFormat)
                actual.Should().BeLessThanOrEqualTo(expected, $"snapshot at cycle {tick}: steady lines can only be served earlier");
            else
                actual.Should().Be(expected, $"snapshot at cycle {tick}");
        }
    }

    [Fact]
    public void NmiEdgeDuringRdyStall_IsLatchedAndServed()
    {
        var bus = new Bus([0xEA, .. Enumerable.Repeat((byte)0xEA, 8)]);
        var cpu = NewCpu(bus);
        cpu.Tick();
        cpu.Tick(); // finish the warm-up NOP

        cpu.Rdy = false;
        cpu.NmiLine = true;
        cpu.Tick();

        cpu.Rdy = true;
        cpu.NmiLine = false;
        for (int tick = 0; tick < 12 && !bus.Reads.Contains(0xFFFA); tick++)
            cpu.Tick();

        bus.Reads.Should().Contain(0xFFFA, "the NMI edge must be sampled while RDY holds the CPU");
    }

    private static ushort ReturnAddressOf(Cpu6502 cpu, Bus bus)
    {
        for (int i = 0; i < 40 && !bus.Reads.Contains(0xFFFE); i++)
            cpu.Tick();

        bus.Reads.Should().Contain(0xFFFE);
        var pushes = bus.Writes.TakeLast(3).ToArray();
        return (ushort)((pushes[0] << 8) | pushes[1]);
    }

    private static Cpu6502 RunTo(int snapshotTick, out Bus bus)
    {
        bus = new Bus([0xEA, 0x1E, 0x00, 0x03, .. Enumerable.Repeat((byte)0xEA, 8)]);
        var cpu = NewCpu(bus);
        cpu.Tick();
        cpu.Tick();
        for (int tick = 1; tick <= snapshotTick; tick++)
        {
            if (tick == 3)
                Raise(cpu, nmi: false);
            cpu.Tick();
        }

        return cpu;
    }

    // A snapshot written before the poll history existed has no PollHistory property: it must load, with steady lines.
    private static byte[] StripPollHistory(byte[] state)
    {
        string json = System.Text.Encoding.UTF8.GetString(state);
        string stripped = System.Text.RegularExpressions.Regex.Replace(json, ",\"PollHistory\":-?\\d+", string.Empty);
        stripped.Should().NotBe(json, "the property must have been present to be removed");
        return System.Text.Encoding.UTF8.GetBytes(stripped);
    }

    private static ushort ExpectedReturn(int length, int cycles, int tick)
    {
        // k <= n-1: polled in this instruction's second-to-last cycle. Later: the NOPs that follow poll in their own first cycle.
        int extra = tick <= cycles - 1 ? 0 : ((tick - cycles) / 2) + 1;
        return (ushort)(Start + WarmUp + length + extra);
    }

    private static ushort RunUntilEntry(byte[] instruction, int assertBeforeTick, bool nmi)
    {
        var bus = new Bus([0xEA, .. instruction, .. Enumerable.Repeat((byte)0xEA, 8)]);
        var cpu = NewCpu(bus);
        ushort vector = nmi ? (ushort)0xFFFA : (ushort)0xFFFE;

        // The first NOP warms the CPU up: a line active before the very first cycle counts as steady (see Tick), which is
        // not what is under test here.
        cpu.Tick();
        cpu.Tick();

        for (int tick = 1; tick <= 40; tick++)
        {
            if (tick == assertBeforeTick)
                Raise(cpu, nmi);

            cpu.Tick();
            if (bus.Reads.Contains(vector))
                break;
        }

        bus.Reads.Should().Contain(vector, "the interrupt must be taken within 40 cycles");
        // The entry sequence pushes PCH, PCL, P: they are the last three writes before the vector read.
        var pushes = bus.Writes.TakeLast(3).ToArray();
        return (ushort)((pushes[0] << 8) | pushes[1]);
    }

    private static void Raise(Cpu6502 cpu, bool nmi)
    {
        if (nmi)
            cpu.RaiseNmi();
        else
            cpu.SetIrq(true);
    }

    private static Cpu6502 NewCpu(Bus bus)
    {
        var cpu = new Cpu6502(bus);
        cpu.SetRegister("PC", Start);
        cpu.SetRegister("SP", 0xFF);
        cpu.SetRegister("X", 1);
        cpu.SetRegister("P", 0x20); // interrupts enabled
        return cpu;
    }

    private sealed class Bus : IBus
    {
        private readonly byte[] _memory = new byte[0x10000];

        public Bus(byte[] code)
        {
            Array.Copy(code, 0, _memory, Start, code.Length);
            _memory[0xFFFC] = 0x00;
            _memory[0xFFFD] = 0x02;
            _memory[0xFFFE] = (byte)(IrqHandler & 0xFF);
            _memory[0xFFFF] = IrqHandler >> 8;
            _memory[0xFFFA] = (byte)(NmiHandler & 0xFF);
            _memory[0xFFFB] = NmiHandler >> 8;
            _memory[IrqHandler] = 0x4C; // JMP self
            _memory[IrqHandler + 1] = (byte)(IrqHandler & 0xFF);
            _memory[IrqHandler + 2] = IrqHandler >> 8;
            _memory[NmiHandler] = 0x4C;
            _memory[NmiHandler + 1] = (byte)(NmiHandler & 0xFF);
            _memory[NmiHandler + 2] = NmiHandler >> 8;
        }

        public List<ushort> Reads { get; } = [];
        public List<byte> Writes { get; } = [];

        public byte Read(uint address)
        {
            Reads.Add((ushort)address);
            return _memory[address & 0xFFFF];
        }

        public void Write(uint address, byte value)
        {
            Writes.Add(value);
            _memory[address & 0xFFFF] = value;
        }
    }
}
