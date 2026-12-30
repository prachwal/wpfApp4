using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Generic PC 386 (T16 stage 2): the 80386 on the AT bus, memory above 1 MiB, A20 (8042 and port 92h), CMOS, optional 387.</summary>
public sealed class Pc386MachineTests(ITestOutputHelper output)
{
    private static readonly MachineProfile Profile = new(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []);

    private static BuiltMachine Build(Pc386Hardware? hardware = null, ReadOnlyMemory<byte>? bios = null) =>
        Pc386Machine.Create(Profile, bios, (hardware ?? Pc386Hardware.Default) with { CmosDirectory = AtTestSupport.TempCmosDirectory() });

    private readonly record struct Run486Sample(double Milliseconds, long Cycles, ulong Instructions, long AllocatedBytes);

    private static Run486Sample Measure486Run(Machine machine, Cpu80386 cpu, IWideBus bus, long cycleBudget)
    {
        var instructionsBefore = Count486RamLoopInstructions(cpu);
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var result = machine.Run(cycleBudget, CancellationToken.None);
        watch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        var instructions = Count486RamLoopInstructions(cpu) - instructionsBefore;

        Assert.Equal(StopReason.BudgetReached, result.Reason);
        Assert.True(result.CyclesExecuted > 0);
        Assert.True(instructions > 0);
        Assert.False(cpu.Shutdown);
        Assert486RamLoopState(cpu, bus);
        return new Run486Sample(watch.Elapsed.TotalMilliseconds, result.CyclesExecuted, instructions, allocated);
    }

    private static ulong Count486RamLoopInstructions(Cpu80386 cpu)
    {
        var loops = unchecked(0u - (uint)cpu.GetRegister("ECX"));
        var tail = (uint)cpu.GetRegister("EIP") switch
        {
            0x200 => 0u,
            0x204 => 1u,
            0x207 => 2u,
            0x20B => 3u,
            0x20D => 4u,
            var eip => throw new InvalidOperationException($"Unexpected 486 RAM-loop EIP: {eip:X8}.")
        };
        return (ulong)loops * 5 + tail;
    }

    private static void Assert486RamLoopState(Cpu80386 cpu, IWideBus bus)
    {
        var value = bus.ReadDword(0x0400);
        var eax = unchecked((uint)cpu.GetRegister("EAX"));
        if ((uint)cpu.GetRegister("EIP") == 0x207)
            Assert.Equal(unchecked(value + 1), eax);
        else
            Assert.Equal(value, eax);
    }

    [Fact]
    public void Create_ShouldBuildAnAtBusWith80386()
    {
        var built = Build();

        Assert.IsType<AtBus>(built.Machine.Bus);
        Assert.IsType<Cpu80386>(built.Machine.Cpu);
        Assert.Equal(Pc386Machine.ClockHz, built.Machine.Timing.CpuClockHz);
        Assert.Equal(16 * 1024 * 1024, ((AtBus)built.Machine.Bus).RamBytes);
        Assert.Contains("hdc", built.Devices.Keys);
        Assert.DoesNotContain("com1", built.Devices.Keys);
    }

    [Theory]
    [InlineData("80486", Cpu80386Model.I80486DX)]
    [InlineData("80486sx", Cpu80386Model.I80486SX)]
    [InlineData("80486dx", Cpu80386Model.I80486DX)]
    [InlineData("80486dx2", Cpu80386Model.I80486DX2)]
    public void Create_ShouldBuildTheSelected80486Model(string cpuName, Cpu80386Model expected)
    {
        var profile = new MachineProfile("generic-pc-486", cpuName, 33_000_000, [], [], []);
        var built = Pc386Machine.Create(profile, hardware: Pc386Hardware.Default with { CmosDirectory = AtTestSupport.TempCmosDirectory() });

        Assert.Equal(expected, Assert.IsType<Cpu80386>(built.Machine.Cpu).Model);
        Assert.NotEqual(0u, Assert.IsType<Cpu80386>(built.Machine.Cpu).GetRegister("CR0") & 0x10);
    }

    [Fact]
    public void Create_ShouldRejectAnotherCpu()
    {
        Assert.Throws<ProfileException>(() => Pc386Machine.Create(new MachineProfile("x", "80286", 6_000_000, [], [], []), null, null, null));
        Assert.Throws<ProfileException>(() => Pc386Machine.Create(new MachineProfile("x", "80386", 0, [], [], []), null, null, null));
    }

    [Fact]
    public void Memory_ShouldBeUsableAbove1MiBAndAbove16MiB_WhenA20IsOpen()
    {
        var built = Build(new Pc386Hardware(RamBytes: 32 * 1024 * 1024));
        var bus = (AtBus)built.Machine.Bus;

        bus.Out(0x92, 0x02);
        bus.Write(0x0010_0000, 0x11);
        bus.Write(0x0100_0000, 0x22);
        bus.Write(0x01FF_FFFF, 0x33);

        Assert.Equal(0x11, bus.Read(0x0010_0000));
        Assert.Equal(0x22, bus.Read(0x0100_0000));
        Assert.Equal(0x33, bus.Read(0x01FF_FFFF));
        Assert.Equal(0xFF, bus.Read(0x0200_0000)); // past the installed RAM
    }

    [Fact]
    public void A20_ShouldFoldMegabyteBitWhenClosed_AndPort92OpensIt()
    {
        var bus = (AtBus)Build().Machine.Bus;
        bus.Write(0x0000_0010, 0x5A);
        bus.Write(0x0010_0010, 0xA5); // A20 closed: lands on 0x10

        Assert.Equal(0xA5, bus.Read(0x0000_0010));
        bus.Out(0x92, 0x02);
        Assert.Equal(0x00, bus.Read(0x0010_0010));
        Assert.Equal(0x02, bus.In(0x92));
    }

    [Fact]
    public void Cmos_ShouldReportInstalledMemoryAndCoprocessor()
    {
        var plain = (AtBus)Build(new Pc386Hardware(RamBytes: 8 * 1024 * 1024)).Machine.Bus;
        plain.Out(0x70, 0x17);
        var low = plain.In(0x71);
        plain.Out(0x70, 0x18);
        Assert.Equal(7 * 1024, low | (plain.In(0x71) << 8)); // extended memory KB
        plain.Out(0x70, 0x14);
        Assert.Equal(0, plain.In(0x71) & 0x02);

        var withFpu = (AtBus)Build(new Pc386Hardware(Coprocessor: true)).Machine.Bus;
        withFpu.Out(0x70, 0x14);
        Assert.Equal(0x02, withFpu.In(0x71) & 0x02);
    }

    [Fact]
    public void Coprocessor_ShouldBeOffByDefault_AndSetEtWhenFitted()
    {
        var cpu = (Cpu80386)Build().Machine.Cpu;
        Assert.Equal(0L, cpu.GetRegister("CR0") & 0x10);

        var withFpu = (Cpu80386)Build(new Pc386Hardware(Coprocessor: true)).Machine.Cpu;
        Assert.Equal(0x10L, withFpu.GetRegister("CR0") & 0x10);
    }

    [Theory]
    [InlineData("80386", false, true)]
    [InlineData("80486dx", false, true)]
    [InlineData("80486dx", true, false)]
    public void FpuUnmaskedError_ShouldUseIrq13Unless486NeIsEnabled(string cpuName, bool neEnabled, bool expectedIrq13)
    {
        var profile = new MachineProfile("generic-pc-486", cpuName, 33_000_000, [], [], []);
        var hardware = Pc386Hardware.Default with { CmosDirectory = AtTestSupport.TempCmosDirectory() };
        var built = Pc386Machine.Create(profile, hardware: hardware);
        var cpu = Assert.IsType<Cpu80386>(built.Machine.Cpu);
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        uint cr0 = unchecked((uint)cpu.GetRegister("CR0"));
        cpu.SetRegister("CR0", (cr0 & ~0x20u) | (neEnabled ? 0x20u : 0u));
        var fpu = new FakeCoprocessor();
        cpu.AttachCoprocessor(fpu);
        bus.AttachCoprocessor(fpu);

        fpu.RaiseError();

        Assert.Equal(expectedIrq13, (bus.InterruptController.Slave.RequestRegister & 0x20) != 0);
    }

    [Fact]
    public void Port92HotReset_ShouldResetTheCpu()
    {
        var built = Build();
        var cpu = (Cpu80386)built.Machine.Cpu;
        var bus = (AtBus)built.Machine.Bus;
        cpu.SetRegister("EAX", 0x1234);

        bus.Out(0x92, 0x01);

        Assert.Equal(0, cpu.GetRegister("EAX"));
    }

    [Fact]
    public void TestBios_ShouldHaltInRealMode()
    {
        var built = Build();
        built.Machine.Reset();
        built.Machine.Run(10_000, CancellationToken.None);
        Assert.True(((Cpu80386)built.Machine.Cpu).Halted);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Run_ShouldNotAllocate_AndReportSpeed()
    {
        var bios = Pc386Machine.CreateTestBios();
        bios[0] = 0xEB; bios[1] = 0xFE; // JMP $: devices advance every batch
        var built = Build(bios: bios);
        built.Machine.Reset();
        built.Machine.Run(200_000, CancellationToken.None);

        var best = double.MaxValue;
        var bytes = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            built.Machine.Run(20_000_000, CancellationToken.None);
            watch.Stop();
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"Pc386 Run 20 M cycles (JMP $ loop): best of 5 = {best:F1} ms, allocations {bytes} B");
        Assert.True(bytes < 4096, $"Run allocated {bytes} B");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Run486Dx2_Ram32Loop_ShouldNotAllocate_AndReportSpeed()
    {
        const long clockHz = 66_000_000L;
        var profile486 = new MachineProfile("generic-pc-486", "80486dx2", clockHz, [], [], []);
        var built = Pc386Machine.Create(
            profile486,
            Pc386Machine.CreateTestBios(),
            new Pc386Hardware(EgaAdapter: true, VgaAdapter: true, CmosDirectory: AtTestSupport.TempCmosDirectory()));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80386>(built.Machine.Cpu);
        // 0000:0200: MOV EAX,[0400]; ADD EAX,EBX; MOV [0400],EAX; DEC ECX; JNZ 0200 (infinite 32-bit RAM loop)
        byte[] program =
        [
            0x66, 0xA1, 0x00, 0x04,       // mov eax, [0x0400]
            0x66, 0x01, 0xD8,             // add eax, ebx
            0x66, 0xA3, 0x00, 0x04,       // mov [0x0400], eax
            0x66, 0x49,                   // dec ecx
            0x75, 0xF1                    // jnz 0200 (never 0 when ecx=0 initially? wait: ecx=0 -> dec=FFFFFFFF != 0)
        ];
        for (var i = 0; i < program.Length; i++) bus.Write((uint)(0x200 + i), program[i]);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EBX", 1);
        cpu.SetRegister("ECX", 0);
        built.Machine.Run(200_000, CancellationToken.None);

        const long budget = 20_000_000;
        var samples = new Run486Sample[5];
        for (var run = 0; run < 5; run++)
            samples[run] = Measure486Run(built.Machine, cpu, bus, budget);

        Array.Sort(samples, static (left, right) => left.Milliseconds.CompareTo(right.Milliseconds));
        var best = samples[0];
        var median = samples[2];
        var bytes = samples.Min(static sample => sample.AllocatedBytes);
        var mCyclesPerSecBest = best.Cycles / (best.Milliseconds * 1000.0);
        var mCyclesPerSecMedian = median.Cycles / (median.Milliseconds * 1000.0);
        var mInstructionsPerSecBest = best.Instructions / (best.Milliseconds * 1000.0);
        var mInstructionsPerSecMedian = median.Instructions / (median.Milliseconds * 1000.0);
        var realtimePct = (mCyclesPerSecBest * 1_000_000.0 / clockHz) * 100.0;
        output.WriteLine($"Pc486DX2 20 M cycles (32-bit RAM loop @ 66 MHz): best/median = {best.Milliseconds:F1}/{median.Milliseconds:F1} ms, {mCyclesPerSecBest:F2}/{mCyclesPerSecMedian:F2} M cycles/s, {mInstructionsPerSecBest:F2}/{mInstructionsPerSecMedian:F2} M instructions/s ({realtimePct:F1}% real-time best), allocations {bytes} B");
        Assert.True(bytes < 4096, $"Run allocated {bytes} B");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Run486Dx2_V86PagedRam32Loop_ShouldNotAllocate_AndReportSpeed()
    {
        const long clockHz = 66_000_000L;
        var profile486 = new MachineProfile("generic-pc-486", "80486dx2", clockHz, [], [], []);
        var built = Pc386Machine.Create(
            profile486,
            Pc386Machine.CreateTestBios(),
            new Pc386Hardware(EgaAdapter: true, VgaAdapter: true, CmosDirectory: AtTestSupport.TempCmosDirectory()));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var wide = Assert.IsAssignableFrom<IWideBus>(bus);
        var cpu = Assert.IsType<Cpu80386>(built.Machine.Cpu);

        // Identity-mapped 4 KB page directory at 0x10000 and page table 0 at 0x11000 (Present | Writable | User).
        wide.WriteDword(0x10000, 0x11007u);
        wide.WriteDword(0x11000, 0x00007u);

        // Same 32-bit RAM loop, executed in V86 mode with paging enabled (mirrors FreeDOS + Jemm386).
        byte[] program =
        [
            0x66, 0xA1, 0x00, 0x04,       // mov eax, [0x0400]
            0x66, 0x01, 0xD8,             // add eax, ebx
            0x66, 0xA3, 0x00, 0x04,       // mov [0x0400], eax
            0x66, 0x49,                   // dec ecx
            0x75, 0xF1                    // jnz 0200
        ];
        for (var i = 0; i < program.Length; i++) bus.Write((uint)(0x200 + i), program[i]);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EBX", 1);
        cpu.SetRegister("ECX", 0);
        cpu.SetRegister("CR3", 0x10000u);
        cpu.SetRegister("CR0", 0x80000011u); // PG | ET | PE
        cpu.SetRegister("EFLAGS", cpu.GetRegister("EFLAGS") | 0x20000u); // VM (V86 mode)

        built.Machine.Run(200_000, CancellationToken.None);
        Assert.True(wide.ReadDword(0x0400) > 1000, "Expected V86 paged loop to execute and increment [0x0400].");

        const long budget = 20_000_000;
        var samples = new Run486Sample[5];
        for (var run = 0; run < 5; run++)
            samples[run] = Measure486Run(built.Machine, cpu, wide, budget);

        Array.Sort(samples, static (left, right) => left.Milliseconds.CompareTo(right.Milliseconds));
        var best = samples[0];
        var median = samples[2];
        var bytes = samples.Min(static sample => sample.AllocatedBytes);
        var mCyclesPerSecBest = best.Cycles / (best.Milliseconds * 1000.0);
        var mCyclesPerSecMedian = median.Cycles / (median.Milliseconds * 1000.0);
        var mInstructionsPerSecBest = best.Instructions / (best.Milliseconds * 1000.0);
        var mInstructionsPerSecMedian = median.Instructions / (median.Milliseconds * 1000.0);
        var realtimePct = (mCyclesPerSecBest * 1_000_000.0 / clockHz) * 100.0;
        output.WriteLine($"Pc486DX2 20 M cycles (V86 paged 32-bit RAM loop @ 66 MHz): best/median = {best.Milliseconds:F1}/{median.Milliseconds:F1} ms, {mCyclesPerSecBest:F2}/{mCyclesPerSecMedian:F2} M cycles/s, {mInstructionsPerSecBest:F2}/{mInstructionsPerSecMedian:F2} M instructions/s ({realtimePct:F1}% real-time best), allocations {bytes} B");
        Assert.True(bytes < 4096, $"Run allocated {bytes} B");
    }

    [Fact]
    public void CdRom_ShouldAnswerOnTheSecondaryChannel_OnlyWhenFitted()
    {
        var without = Assert.IsType<AtBus>(Pc386Machine.Create(Profile, hardware: Pc386Hardware.Default with { CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);
        Assert.Null(without.CdController);
        Assert.Equal(0xFF, without.In(0x177)); // nothing there, as before

        var bus = Assert.IsType<AtBus>(Pc386Machine.Create(Profile, hardware: Pc386Hardware.Default with { CdRom = true, CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);
        Assert.NotNull(bus.CdController);
        Assert.Equal(0x14, bus.In(0x174)); // the ATAPI signature on the secondary channel
        Assert.Equal(0xEB, bus.In(0x175));
    }

    [Fact]
    public void CdRom_IdentifyPacketDevice_ShouldWorkThroughTheBusWithWordAccessAndRaiseIrq15()
    {
        var bus = Assert.IsType<AtBus>(Pc386Machine.Create(Profile, hardware: Pc386Hardware.Default with { CdRom = true, CmosDirectory = AtTestSupport.TempCmosDirectory() }).Machine.Bus);
        bus.Out(0x176, 0xA0);
        bus.Out(0x177, 0xA1); // IDENTIFY PACKET DEVICE
        Assert.NotEqual(0, bus.In(0x177) & 0x08);
        Assert.Equal(0x8580, bus.InWord(0x170));
        Assert.NotEqual(0, bus.InterruptController.Slave.RequestRegister & 0x80); // IRQ 15 = slave line 7

        bus.Out(0x376, 0x04); // SRST
        Assert.Equal(0x80, bus.In(0x376));
    }

    [Fact]
    public void Com2_WithCom1SerialMouse_RegistersSerialLineOnCom2_AndFiresIrq3Independently()
    {
        var built = Build(Pc386Hardware.Default with
        {
            Com1 = true,
            SerialMouse = true,
            Com2 = true,
            Com2Jumpers = new PcPortConfig(0x2F8, 3),
        });
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        Assert.True(built.Devices.ContainsKey("com1"));
        Assert.True(built.Devices.ContainsKey("com2"));
        Assert.True(built.Devices.ContainsKey("serial-mouse"));
        Assert.Same(built.Devices["com2"], built.Devices["serial-line"]);
        Assert.NotNull(bus.Com1);
        Assert.NotNull(bus.Com2);

        // Scratchpad registers on COM1 (3FFh) and COM2 (2FFh) remain independent.
        bus.Out(0x3FF, 0x3A);
        bus.Out(0x2FF, 0x7C);
        Assert.Equal(0x3A, bus.In(0x3FF));
        Assert.Equal(0x7C, bus.In(0x2FF));

        // Enable OUT2 (MCR bit 3) + THRE interrupt (IER bit 1) on COM2 and verify IRQ 3.
        bus.Out(0x2FC, 0x08);
        bus.Out(0x2F9, 0x02);
        Assert.NotEqual(0, bus.InterruptController.Master.RequestRegister & (1 << 3));
        Assert.Equal(0, bus.InterruptController.Master.RequestRegister & (1 << 4));
    }

    [Fact]
    public void WideBus_ShouldHandleRamBiosVideoBoundaryAndA20WrapCorrectly()
    {
        var bios = Pc386Machine.CreateTestBios();
        var built = Build(Pc386Hardware.Default with { EgaAdapter = true, VgaAdapter = true }, bios);
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var wide = Assert.IsAssignableFrom<IWideBus>(bus);

        // Dense RAM 16-bit and 32-bit
        wide.WriteDword(0x1000, 0x12345678u);
        Assert.Equal(0x12345678u, wide.ReadDword(0x1000));
        wide.WriteWord(0x1002, 0xABCD);
        Assert.Equal(0xABCDu, wide.ReadWord(0x1002));
        Assert.Equal(0xABCD5678u, wide.ReadDword(0x1000));

        // Boundary before VGA aperture (0x9FFFF..0xA0000) must sync/split cleanly
        var synced = false;
        bus.BeforeDeviceAccess = () => synced = true;
        wide.WriteWord(0x9FFFF, 0xBEEF);
        Assert.Equal(0xEF, bus.Read(0x9FFFF));
        Assert.True(synced);

        // BIOS ROM write is ignored; 32-bit read matches byte reads
        var romDword = wide.ReadDword(0xFFFF0);
        wide.WriteDword(0xFFFF0, 0);
        Assert.Equal(romDword, wide.ReadDword(0xFFFF0));

        // A20 disabled: 0xFFFFF (BIOS ROM) + 1 wraps to 0x00000 instead of 0x100000
        var biosLast = bus.Read(0xFFFFF);
        bus.Out(0x92, 0x02);
        bus.Write(0x100000, 0x33);
        bus.Out(0x92, 0x00);
        bus.Write(0x00000, 0x22);
        Assert.Equal((ushort)(biosLast | (0x22 << 8)), wide.ReadWord(0xFFFFF));
        bus.Out(0x92, 0x02);
        Assert.Equal((ushort)(biosLast | (0x33 << 8)), wide.ReadWord(0xFFFFF));
    }

    private sealed class FakeCoprocessor : ICoprocessor8087
    {
        public event Action? UnmaskedErrorRaised;
        public bool Busy => false;
        public void RaiseError() => UnmaskedErrorRaised?.Invoke();
        public void Reset() { }
        public void Execute(byte esc, byte modrm, RmOperand operand) { }
        public int DrainBusyCycles() => 0;
        public void Elapse(int cycles) { }
    }
}
