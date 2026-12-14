using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Fpu80387Tests
{
    [Fact]
    public void CoprocessorNaming_ShouldPair80386With80387() =>
        Assert.Equal("80387", CoprocessorNaming.For("80386"));

    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[1 << 22];
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private sealed class Host : ICoprocessorHost
    {
        public ushort AX { get; set; }
        public ushort CodeSegment => 0x1000;
        public ushort InstructionOffset => 0x5678;
        public uint InstructionOffset32 => 0x12345678;
        public bool OperandSize32 { get; set; }
        public int LinearAddress(ushort segment, ushort offset) => (segment << 4) + offset;
        public int LinearAddress(ushort segment, uint offset) => unchecked((int)((segment << 4) + offset));
    }

    private static (Fpu80387 Fpu, Fpu8087State State, Ram Ram, Host Host) Create()
    {
        var state = new Fpu8087State();
        var ram = new Ram();
        var host = new Host();
        return (new Fpu80387(state, ram, host), state, ram, host);
    }

    [Fact]
    public void Snapshot_ShouldRestoreCoreAndInstructionTiming()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 0.75;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFE, new RmOperand(0)); // FSIN
        var saved = fpu.Capture80387Snapshot();
        Assert.True(saved.BusyCycles > 0);
        Assert.True(saved.SkipNextElapse);

        fpu.Reset();
        fpu.Restore80387Snapshot(saved);
        Assert.Equal(Math.Sin(0.75), state.Stack[0], 14);
        Assert.True(state.SlotOccupied[0]);
        fpu.Elapse(10); // the ESC step does not consume its own time
        fpu.Elapse(7);
        var partial = fpu.Capture80387Snapshot();
        Assert.False(partial.SkipNextElapse);
        Assert.Equal(saved.BusyCycles - 7, partial.BusyCycles);
        fpu.Reset();
        fpu.Restore80387Snapshot(partial);
        fpu.Elapse(3);
        Assert.Equal(partial.BusyCycles - 3, fpu.DrainBusyCycles());
    }

    [Fact]
    public void Snapshot_ShouldRejectInvalidTimingOrCoreBeforeChangingState()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 1.0;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFE, new RmOperand(0));
        var saved = fpu.Capture80387Snapshot();
        var invalidTiming = saved with { BusyCycles = -1 };
        var invalidCore = saved with { Core = saved.Core with { State = new Fpu8087State { Top = 8 } } };

        Assert.Throws<InvalidDataException>(() => fpu.Restore80387Snapshot(invalidTiming));
        Assert.Throws<InvalidDataException>(() => fpu.Restore80387Snapshot(invalidCore));
        Assert.Equal(saved.BusyCycles, fpu.Capture80387Snapshot().BusyCycles);
        Assert.Equal(saved.Core.State.Stack[0], state.Stack[0]);
    }

    [Fact]
    public void FsinAndFcos_ShouldMatchIndependentReferenceValues()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 0.75;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFE, new RmOperand(0));
        Assert.Equal(0.681638760023334166, state.Stack[0], 14);
        state.Stack[0] = 0.75;
        fpu.Execute(0xD9, 0xFF, new RmOperand(0));
        Assert.Equal(0.731688868873820897, state.Stack[0], 14);
        Assert.False(state.C2);
    }

    [Fact]
    public void TrigWithInfinity_ShouldRaiseInvalidInsteadOfRangeCondition()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = double.PositiveInfinity;
        state.SlotOccupied[0] = true;

        fpu.Execute(0xD9, 0xFE, new RmOperand(0));

        Assert.True(state.InvalidError);
        Assert.True(double.IsNaN(state.Stack[0]));
        Assert.False(state.C2);
    }

    [Fact]
    public void FsinOutOfRange_ShouldSetC2AndPreserveOperand()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = Math.ScaleB(1.0, 63);
        state.SlotOccupied[0] = true;

        fpu.Execute(0xD9, 0xFE, new RmOperand(0));

        Assert.True(state.C2);
        Assert.Equal(Math.ScaleB(1.0, 63), state.Stack[0]);
        Assert.False(state.InvalidError);
    }

    [Fact]
    public void Fsincos_ShouldPushSineAndLeaveCosineBelowIt()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 0.5;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFB, new RmOperand(0));
        Assert.Equal(Math.Sin(0.5), state.Stack[state.Top], 14);
        Assert.Equal(Math.Cos(0.5), state.Stack[(state.Top + 1) & 7], 14);
    }

    [Fact]
    public void FptanAndFpatan_ShouldMatchIndependentReferenceValues()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 0.5;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xF2, new RmOperand(0)); // FPTAN: ST0=1, ST1=tan(input)
        Assert.Equal(1, state.Stack[state.Top]);
        Assert.Equal(0.546302489843790513, state.Stack[(state.Top + 1) & 7], 14);

        state.Stack[0] = 1;
        state.Stack[1] = 0.5;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;
        state.Top = 0;
        fpu.Execute(0xD9, 0xF3, new RmOperand(0)); // FPATAN: atan2(ST1, ST0), then pop
        Assert.Equal(1, state.Top);
        Assert.Equal(0.4636476090008061, state.Stack[state.Top], 14);
    }

    [Fact]
    public void Fsetpm_ShouldLeave387StateUnchanged()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 3.25;
        state.SlotOccupied[0] = true;
        state.ControlWord = 0x037F;
        state.StatusWord = 0x1200;

        fpu.Execute(0xDB, 0xE4, new RmOperand(0));

        Assert.Equal(3.25, state.Stack[0]);
        Assert.Equal((ushort)0x037F, state.ControlWord);
        Assert.Equal((ushort)0x1200, state.StatusWord);
    }

    [Fact]
    public void Fprem1_ShouldUseNearestEvenQuotientAndSetQuotientBits()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 7;
        state.Stack[1] = 2;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;
        fpu.Execute(0xD9, 0xF5, new RmOperand(0));
        Assert.Equal(-1, state.Stack[0]);
        Assert.True(state.C0); // Q2 from the rounded quotient 4
        Assert.False(state.C3);
        Assert.False(state.C1);
        Assert.False(state.C2);
    }

    [Fact]
    public void Fprem1Partial_ShouldSetC2UntilReductionCompletes()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = Math.ScaleB(1.0, 100);
        state.Stack[1] = 1;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;

        fpu.Execute(0xD9, 0xF5, new RmOperand(0));

        Assert.True(state.C2);
        Assert.Equal(0, state.Stack[0]);
    }

    [Fact]
    public void Fucom_ShouldReportUnorderedWithoutPopping()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = double.NaN;
        state.Stack[1] = 1;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;
        fpu.Execute(0xDD, 0xE1, new RmOperand(0));
        Assert.True(state.C0 && state.C2 && state.C3);
        Assert.Equal(0, state.Top);
    }

    [Fact]
    public void FucompAndFucompp_ShouldPopOneAndTwoStackEntries()
    {
        var (fpu, state, _, _) = Create();
        state.Stack[0] = 1;
        state.Stack[1] = 2;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;

        fpu.Execute(0xDD, 0xE9, new RmOperand(0)); // FUCOMP ST(1)

        Assert.True(state.C0);
        Assert.Equal(1, state.Top);

        state.Top = 0;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;
        fpu.Execute(0xDA, 0xE9, new RmOperand(0)); // FUCOMPP

        Assert.Equal(2, state.Top);
        Assert.False(state.SlotOccupied[0]);
        Assert.False(state.SlotOccupied[1]);
    }

    [Fact]
    public void Environment32_ShouldStoreAndLoadFullPointersAtA32BitOffset()
    {
        var (fpu, state, ram, host) = Create();
        host.OperandSize32 = true;
        const uint offset = 0x23456;
        state.IpOffset = 0x89ABCDEF;
        state.IpSelector = 0x1234;
        state.Opcode = 0x3B7;
        state.DataOffset = 0x76543210;
        state.DataSelector = 0x5678;
        fpu.Execute(0xD9, 0x30, new RmOperand(0, offset)); // FSTENV [offset]
        Assert.Equal(0x89ABCDEFu, BitConverter.ToUInt32(ram.Memory, (int)offset + 12));
        Assert.Equal(0x1234, BitConverter.ToUInt16(ram.Memory, (int)offset + 16));
        Assert.Equal(0x3B7, BitConverter.ToUInt16(ram.Memory, (int)offset + 18));
        Assert.Equal(0x76543210u, BitConverter.ToUInt32(ram.Memory, (int)offset + 20));
        Assert.Equal(0x5678, BitConverter.ToUInt16(ram.Memory, (int)offset + 24));

        BitConverter.GetBytes(0xFEDCBA98u).CopyTo(ram.Memory, (int)offset + 12);
        BitConverter.GetBytes((ushort)0x4321).CopyTo(ram.Memory, (int)offset + 16);
        BitConverter.GetBytes(0x10203040u).CopyTo(ram.Memory, (int)offset + 20);
        BitConverter.GetBytes((ushort)0x8765).CopyTo(ram.Memory, (int)offset + 24);
        fpu.Execute(0xD9, 0x20, new RmOperand(0, offset)); // FLDENV [offset]
        Assert.Equal(0xFEDCBA98u, state.IpOffset);
        Assert.Equal(0x4321, state.IpSelector);
        Assert.Equal(0x10203040u, state.DataOffset);
        Assert.Equal(0x8765, state.DataSelector);
    }

    [Fact]
    public void FsaveAndFrstor32_ShouldRoundTripEnvironmentAndStack()
    {
        var (fpu, state, ram, host) = Create();
        host.OperandSize32 = true;
        state.Top = 3;
        for (var i = 0; i < 8; i++)
        {
            state.Stack[i] = i + 0.25;
            state.SlotOccupied[i] = true;
        }
        state.IpOffset = 0x12345678;
        state.DataOffset = 0x87654321;
        const uint offset = 0x3000;
        fpu.Execute(0xDD, 0x30, new RmOperand(0, offset)); // FSAVE [offset]
        Assert.Equal((ushort)0, state.StatusWord);
        fpu.Execute(0xDD, 0x20, new RmOperand(0, offset)); // FRSTOR [offset]
        Assert.Equal(3, state.Top);
        Assert.Equal(0x12345678u, state.IpOffset);
        Assert.Equal(0x87654321u, state.DataOffset);
        for (var i = 0; i < 8; i++) Assert.Equal(i + 0.25, state.Stack[i]);
    }

    [Fact]
    public void Pc386Machine_ShouldRunFsinFcosAndFprem1Through80387()
    {
        var bios = Pc386Machine.CreateTestBios();
        byte[] biosEntry = [0xEA, 0x00, 0x05, 0x00, 0x00]; // JMP 0000:0500 from the reset entry
        biosEntry.CopyTo(bios, 0);
        var profile = new MachineProfile(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []);
        var built = Pc386Machine.Create(profile, bios, new Pc386Hardware(Coprocessor: true, CmosDirectory: Path.Combine(Path.GetTempPath(), "wpfapp4-tests-cmos")));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80386>(built.Machine.Cpu);
        byte[] program =
        [
            0xD9, 0xE8, 0xD9, 0xFE, 0xDD, 0x1E, 0x00, 0x03, // FLD1; FSIN; FSTP qword [0300]
            0xD9, 0xE8, 0xD9, 0xFF, 0xDD, 0x1E, 0x08, 0x03, // FLD1; FCOS; FSTP qword [0308]
            0xDD, 0x06, 0x18, 0x02, 0xDD, 0x06, 0x10, 0x02, // FLD qword [0218]=2; FLD qword [0210]=7
            0xD9, 0xF5, 0xDD, 0x1E, 0x10, 0x03, 0xF4 // FPREM1; FSTP qword [0310]; HLT
        ];
        for (var i = 0; i < program.Length; i++) bus.Write(0x500u + (uint)i, program[i]);
        WriteDouble(bus, 0x210, 7);
        WriteDouble(bus, 0x218, 2);
        built.Machine.Run(20_000, CancellationToken.None);
        Assert.True(cpu.Halted);
        Assert.Equal(Math.Sin(1), ReadDouble(bus, 0x300), 14);
        Assert.Equal(Math.Cos(1), ReadDouble(bus, 0x308), 14);
        Assert.Equal(-1, ReadDouble(bus, 0x310));
        Assert.Equal(0x10L, cpu.GetRegister("CR0") & 0x10); // ET identifies the attached 80387.
    }

    [Fact]
    public void Cpu80386_ShouldRaiseNmWhenEmIsSet()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xD9; ram.Memory[0x501] = 0xE8;
        BitConverter.GetBytes((ushort)0x0600).CopyTo(ram.Memory, 7 * 4);
        BitConverter.GetBytes((ushort)0x0000).CopyTo(ram.Memory, 7 * 4 + 2);
        ram.Memory[0x600] = 0xF4;
        var cpu = new Cpu80386(ram, ram);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x500);
        cpu.SetRegister("CR0", 0x04);
        cpu.AttachCoprocessor(new Fpu80387(new Fpu8087State(), ram, cpu));
        cpu.SetRegister("CR0", 0x04);
        cpu.Step();
        Assert.Equal((byte)7, cpu.LastFaultVector);
        Assert.Equal(0x600, cpu.GetRegister("EIP"));
    }

    [Theory]
    [InlineData(0x08, false)] // TS without MP does not trap WAIT.
    [InlineData(0x0A, true)]  // MP and TS trap WAIT.
    [InlineData(0x02, false)] // MP without TS does not trap WAIT.
    [InlineData(0x00, false)]
    public void Cpu80386_WaitShouldApplyMpTsRule(uint cr0, bool shouldFault)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0x9B;
        BitConverter.GetBytes((ushort)0x0600).CopyTo(ram.Memory, 7 * 4);
        BitConverter.GetBytes((ushort)0x0000).CopyTo(ram.Memory, 7 * 4 + 2);
        ram.Memory[0x600] = 0xF4;
        var cpu = new Cpu80386(ram, ram);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x500);
        cpu.SetRegister("CR0", cr0);

        cpu.Step();

        Assert.Equal(shouldFault ? (byte)7 : null, cpu.LastFaultVector);
        Assert.Equal(shouldFault ? 0x600u : 0x501u, cpu.GetRegister("EIP"));
    }

    [Theory]
    [InlineData(0x00, false)]
    [InlineData(0x02, false)] // MP alone does not block ESC.
    [InlineData(0x04, true)]  // EM blocks ESC.
    [InlineData(0x08, true)]  // TS blocks ESC even when MP is clear.
    [InlineData(0x0C, true)]
    public void Cpu80386_EscShouldApplyEmTsRule(uint cr0, bool shouldFault)
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0xD9;
        ram.Memory[0x501] = 0xE8;
        BitConverter.GetBytes((ushort)0x0600).CopyTo(ram.Memory, 7 * 4);
        BitConverter.GetBytes((ushort)0x0000).CopyTo(ram.Memory, 7 * 4 + 2);
        ram.Memory[0x600] = 0xF4;
        var cpu = new Cpu80386(ram, ram);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x500);
        cpu.SetRegister("CR0", cr0);

        cpu.Step();

        Assert.Equal(shouldFault ? (byte)7 : null, cpu.LastFaultVector);
        Assert.Equal(shouldFault ? 0x600u : 0x502u, cpu.GetRegister("EIP"));
    }

    [Fact]
    public void Cpu80386_ShouldUseProtected32BitEnvironmentAndFullEffectiveAddress()
    {
        var ram = new Ram();
        byte[] program = [0xD9, 0xE8, 0xD9, 0x35, 0x00, 0x00, 0x10, 0x00]; // FLD1; FSTENV [00100000h]
        program.CopyTo(ram.Memory, 0x100);
        var cpu = new Cpu80386(ram, ram);
        cpu.State.CR0 = 1;
        cpu.State.CS = 8;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, false, true);
        cpu.State.EIP = 0x100;
        cpu.State.DS = 0x10;
        cpu.State.DsCache = new(0x10, 0x2000, uint.MaxValue, 0x93, true, false, true);
        cpu.AttachCoprocessor(new Fpu80387(new Fpu8087State(), ram, cpu));

        cpu.Step();
        cpu.Step();

        Assert.Equal(0x100u, BitConverter.ToUInt32(ram.Memory, 0x102000 + 12));
        Assert.Equal(8, BitConverter.ToUInt16(ram.Memory, 0x102000 + 16));
    }

    [Fact]
    public void Cpu80386_RealModeOperandSizePrefixShouldSelect32BitFpuEnvironment()
    {
        var ram = new Ram();
        byte[] program = [0xD9, 0xE8, 0x66, 0xD9, 0x36, 0x00, 0x06]; // FLD1; FSTENV [0600] with 32-bit environment
        program.CopyTo(ram.Memory, 0x500);
        ram.Memory[0x61C] = 0xA5; // first byte after the 28-byte environment
        var cpu = new Cpu80386(ram, ram);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x500);
        cpu.AttachCoprocessor(new Fpu80387(new Fpu8087State(), ram, cpu));

        cpu.Step();
        cpu.Step();

        Assert.Equal(0x500u, BitConverter.ToUInt32(ram.Memory, 0x60C));
        Assert.Equal((ushort)0, BitConverter.ToUInt16(ram.Memory, 0x610));
        Assert.Equal((byte)0xA5, ram.Memory[0x61C]);
    }

    [Fact]
    public void UnmaskedInvalid_ShouldReachAtIrq13()
    {
        var bus = new AtBus(2 * 1024 * 1024, profile: "generic-pc-386", cpuClockHz: 20_000_000, bios: new byte[0x10000]);
        var cpu = new Cpu80386(bus, bus);
        var state = new Fpu8087State { InvalidMask = false };
        state.Stack[0] = double.NaN;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu80387(state, bus, cpu);
        bus.AttachCoprocessor(fpu);

        fpu.Execute(0xD9, 0xFE, new RmOperand(0)); // FSIN QNaN raises an unmasked invalid operation.

        Assert.True((bus.InterruptController.Slave.RequestRegister & (1 << 5)) != 0);

        bus.Reset();

        Assert.Equal(0, bus.InterruptController.Slave.RequestRegister & (1 << 5));
        Assert.False(state.InvalidError);
        Assert.All(state.SlotOccupied, occupied => Assert.False(occupied));
    }

    [Fact]
    public void MaskedInvalid_ShouldNotAssertIrq13()
    {
        var bus = new AtBus(2 * 1024 * 1024, profile: "generic-pc-386", cpuClockHz: 20_000_000, bios: new byte[0x10000]);
        var cpu = new Cpu80386(bus, bus);
        var state = new Fpu8087State();
        state.Stack[0] = double.NaN;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu80387(state, bus, cpu);
        bus.AttachCoprocessor(fpu);

        fpu.Execute(0xD9, 0xFE, new RmOperand(0));

        Assert.True(state.InvalidError);
        Assert.Equal(0, bus.InterruptController.Slave.RequestRegister & (1 << 5));
    }

    [Fact]
    public void Cpu80386_ShouldTranslateFpuAccessAbove16MiBThroughPaging()
    {
        var bus = new AtBus(64 * 1024 * 1024, profile: "generic-pc-386", cpuClockHz: 20_000_000, bios: new byte[0x10000]);
        var cpu = new Cpu80386(bus, bus);
        byte[] program = [0xD9, 0xE8, 0xD9, 0x35, 0x00, 0x00, 0x00, 0x01]; // FLD1; FSTENV [linear 01000000h]
        for (var i = 0; i < program.Length; i++) bus.Write(0x100u + (uint)i, program[i]);
        WriteDword(bus, 0x1000, 0x00003003); // PDE 0: code at physical 0
        WriteDword(bus, 0x1010, 0x00004003); // PDE 4: linear 16 MiB page table
        WriteDword(bus, 0x3000, 0x00000003); // PTE 0 -> physical 0
        WriteDword(bus, 0x4000, 0x02000003); // linear 16 MiB -> physical 32 MiB
        cpu.State.CR3 = 0x1000;
        cpu.State.CR0 = 0x80000001;
        cpu.State.CS = 8;
        cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, false, true);
        cpu.State.EIP = 0x100;
        cpu.State.DS = 0x10;
        cpu.State.DsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        bus.AttachCpu(cpu);
        var fpu = new Fpu80387(new Fpu8087State(), bus, cpu);
        bus.AttachCoprocessor(fpu);
        cpu.AttachCoprocessor(fpu);

        cpu.Step();
        cpu.Step();

        Assert.Equal(0x100u, BitConverter.ToUInt32(ReadBytes(bus, 0x0200000C, 4), 0));
    }

    private static void WriteDouble(AtBus bus, uint address, double value)
    {
        var bytes = BitConverter.GetBytes(value);
        for (var i = 0; i < bytes.Length; i++) bus.Write(address + (uint)i, bytes[i]);
    }

    private static double ReadDouble(AtBus bus, uint address)
    {
        var bytes = new byte[8];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = bus.Read(address + (uint)i);
        return BitConverter.ToDouble(bytes);
    }

    private static void WriteDword(AtBus bus, uint address, uint value)
    {
        for (var i = 0; i < 4; i++) bus.Write(address + (uint)i, (byte)(value >> (i * 8)));
    }

    private static byte[] ReadBytes(AtBus bus, uint address, int count)
    {
        var bytes = new byte[count];
        for (var i = 0; i < count; i++) bytes[i] = bus.Read(address + (uint)i);
        return bytes;
    }
}
