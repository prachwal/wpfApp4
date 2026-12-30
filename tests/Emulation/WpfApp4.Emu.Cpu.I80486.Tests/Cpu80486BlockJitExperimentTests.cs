using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486BlockJitExperimentTests(ITestOutputHelper output)
{
    private const int Iterations = 5_000_000;
    private const int HotThreshold = 8;

    [Fact]
    public void CpuRegisterBlockJit_ShouldMatchStepBatchAndMeasureBlockModes()
    {
        var fixture = CreateCpuFixture();
        var branchCpu = CreateCpuFixture();
        branchCpu.Cpu.SetRegister("EIP", 0x20A);
        var branchCycles = branchCpu.Cpu.StepBatch(1, out _);
        var loopCycles = fixture.Metadata.TotalBaseCycles + branchCycles;
        var cycleBudget = checked(loopCycles * Iterations);

        var jitCache = new DecodedBlockJitCache(capacity: 16, hotThreshold: HotThreshold);
        var compileClock = Stopwatch.StartNew();
        DecodedBlockJitDelegate? compiled = null;
        for (var call = 0; call < HotThreshold; call++)
            jitCache.TryGetOrCompile(fixture.Key, fixture.Bus.Memory, fixture.Block.AsSpan(0, fixture.Metadata.InstructionCount), out compiled);
        compileClock.Stop();
        Assert.NotNull(compiled);

        var partialInterpreter = CreateCpuFixture();
        var partialJit = CreateCpuFixture();
        var interpretedPartial = partialInterpreter.Cpu.ExecuteDecodedBlockForExperiment(
            partialInterpreter.Block.AsSpan(0, partialInterpreter.Metadata.InstructionCount), 1);
        Assert.True(jitCache.TryGetOrCompile(partialJit.Key, partialJit.Bus.Memory,
            partialJit.Block.AsSpan(0, partialJit.Metadata.InstructionCount), out var partialRunner));
        var jitPartial = partialRunner!(partialJit.Cpu, 1);
        Assert.Equal(1, interpretedPartial.InstructionsCompleted);
        Assert.Equal(1, (int)(jitPartial >> 32));
        Assert.Equal(interpretedPartial.Cycles, (int)jitPartial);
        Assert.Equal(Snapshot(partialInterpreter.Cpu), Snapshot(partialJit.Cpu));

        var stepBatch = MeasureCpu(cpuFixture => RunStepBatch(cpuFixture, cycleBudget));
        var interpretedBlocks = MeasureCpu(blockFixture => RunInterpretedBlocks(blockFixture));
        var jitBlocks = MeasureCpu(blockFixture => RunJitBlocks(blockFixture, jitCache));

        Assert.Equal(stepBatch.State, interpretedBlocks.State);
        Assert.Equal(stepBatch.State, jitBlocks.State);

        var evictingFixture = CreateCpuFixture(0x210);
        Assert.False(jitCache.TryGetOrCompile(evictingFixture.Key, evictingFixture.Bus.Memory,
            evictingFixture.Block.AsSpan(0, evictingFixture.Metadata.InstructionCount), out _));
        output.WriteLine($"T06 CPU blocks ({Iterations:N0} loops, Release, 20M instrukcji): StepBatch {Format(stepBatch)}; blocks {Format(interpretedBlocks)}; JIT {Format(jitBlocks)}; cold compile {compileClock.Elapsed.TotalMilliseconds:F3} ms; hits={jitCache.Hits}; evictions={jitCache.Evictions}; byte mismatches={jitCache.ByteMismatches}; fallback={jitCache.Fallbacks}; threshold={HotThreshold}");
    }

    private static Measurement MeasureCpu(Func<CpuFixture, CpuSnapshot> run)
    {
        _ = run(CreateCpuFixture());
        var samples = new double[5];
        var allocated = long.MaxValue;
        CpuSnapshot state = default;
        for (var pass = 0; pass < samples.Length; pass++)
        {
            var fixture = CreateCpuFixture();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            state = run(fixture);
            clock.Stop();
            samples[pass] = clock.Elapsed.TotalMilliseconds;
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Array.Sort(samples);
        return new(samples[0], samples[2], allocated, state);
    }

    private static CpuSnapshot RunStepBatch(CpuFixture fixture, int cycleBudget)
    {
        var consumed = fixture.Cpu.StepBatch(cycleBudget, out var halted);
        if (halted || consumed != cycleBudget) throw new InvalidOperationException("StepBatch nie wykonał dokładnego budżetu pętli.");
        return Snapshot(fixture.Cpu);
    }

    private static CpuSnapshot RunInterpretedBlocks(CpuFixture fixture)
    {
        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            var result = fixture.Cpu.ExecuteDecodedBlockForExperiment(fixture.Block.AsSpan(0, fixture.Metadata.InstructionCount), int.MaxValue);
            if (result.InstructionsCompleted != fixture.Metadata.InstructionCount) throw new InvalidOperationException("Interpreter nie wykonał pełnego bloku.");
            fixture.Cpu.StepBatch(1, out _);
        }
        return Snapshot(fixture.Cpu);
    }

    private static CpuSnapshot RunJitBlocks(CpuFixture fixture, DecodedBlockJitCache cache)
    {
        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            if (!cache.TryGetOrCompile(fixture.Key, fixture.Bus.Memory,
                    fixture.Block.AsSpan(0, fixture.Metadata.InstructionCount), out var jit))
                throw new InvalidOperationException("JIT cache nie zwrócił rozgrzanego bloku.");
            var packed = jit!(fixture.Cpu, int.MaxValue);
            if ((int)(packed >> 32) != fixture.Metadata.InstructionCount) throw new InvalidOperationException("JIT nie wykonał pełnego bloku.");
            fixture.Cpu.StepBatch(1, out _);
        }
        return Snapshot(fixture.Cpu);
    }

    private static CpuSnapshot Snapshot(Cpu80386 cpu)
        => new(cpu.State.EAX, cpu.State.EIP, cpu.State.EFLAGS, cpu.TotalCycles);

    private static string Format(Measurement measurement)
    {
        var mInstructionsPerSecond = Iterations * 4d / (measurement.BestMilliseconds * 1000d);
        var mCyclesPerSecond = measurement.State.Cycles / (measurement.BestMilliseconds * 1000d);
        return $"{measurement.BestMilliseconds:F2} ms best/{measurement.MedianMilliseconds:F2} ms med, {mInstructionsPerSecond:F2} M instr/s, {mCyclesPerSecond:F2} M cyc/s, {mCyclesPerSecond / 66d * 100:F1}% RT, {measurement.AllocatedBytes} B";
    }

    private static CpuFixture CreateCpuFixture(uint startEip = 0x200)
    {
        byte[] program = [0x66, 0x40, 0x66, 0x83, 0xC0, 0x01, 0x66, 0x83, 0xE0, 0x7F, 0xEB, 0xF4];
        var bus = new JitBenchmarkBus();
        Array.Copy(program, 0, bus.Memory, (int)startEip, program.Length);
        var cpu = new Cpu80386(bus, new NullJitPorts(), Cpu80386Model.I80486DX2);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", startEip);
        cpu.SetRegister("EAX", 1);
        var block = new DecodedBlockInstruction[16];
        if (!cpu.TryBuildDecodedBlock(bus.Memory, (int)startEip, startEip, 0xFFFF, 1, 0, 0, block, out var metadata))
            throw new InvalidOperationException("Nie udało się zbudować bloku rejestrowego.");
        var key = new DecodedBlockCacheKey(0, 0, startEip, 0, 0xFFFF, 1, false, false, false, false, true);
        return new(cpu, bus, block, metadata, key);
    }

    private sealed record CpuFixture(Cpu80386 Cpu, JitBenchmarkBus Bus, DecodedBlockInstruction[] Block, DecodedBlockMetadata Metadata, DecodedBlockCacheKey Key);
    private readonly record struct CpuSnapshot(uint Eax, uint Eip, uint Eflags, long Cycles);
    private readonly record struct Measurement(double BestMilliseconds, double MedianMilliseconds, long AllocatedBytes, CpuSnapshot State);

    private sealed class JitBenchmarkBus : IDirectRamBus
    {
        public readonly byte[] Memory = new byte[0x1000000];
        public byte[] DenseRam => Memory;
        public uint LowRamEnd => (uint)Memory.Length;
        public uint HighRamStart => uint.MaxValue;
        public bool A20Enabled => true;
        public byte Read(uint address) => Memory[address & 0xFFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFFF] = value;
        public bool TryGetCodePage(uint physicalPage, out byte[] buffer, out int pageOffset)
        {
            buffer = Memory;
            pageOffset = (int)(physicalPage & 0xFFFFF000u);
            return pageOffset + 0x1000 <= Memory.Length;
        }
    }

    private sealed class NullJitPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
