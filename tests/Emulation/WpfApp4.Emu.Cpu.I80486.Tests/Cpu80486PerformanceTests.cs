using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486PerformanceTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("register-alu-jcc", new byte[] { 0x40, 0x75, 0xFD })]
    [InlineData("ram32-real", new byte[] { 0x66, 0xA1, 0x00, 0x03, 0x66, 0x40, 0x66, 0xA3, 0x00, 0x03, 0xEB, 0xF4 })]
    [InlineData("v86-paged", new byte[] { 0xA1, 0x00, 0x03, 0x40, 0xA3, 0x00, 0x03, 0xEB, 0xF6 })]
    [InlineData("flat32-protected", new byte[] { 0x40, 0x75, 0xFD })]
    public void StepBatch_CpuOnlyWorkload_ShouldReportBestOfFive(string workload, byte[] program)
    {
        const int cycles = 2_000_000;
        const int warmupRuns = 5;
        var best = double.MaxValue;
        var medianSamples = new double[5];
        var instructionRates = new double[5];
        var allocated = long.MaxValue;
        for (var run = 0; run < warmupRuns + medianSamples.Length; run++)
        {
            var bus = new BenchmarkBus();
            Array.Copy(program, 0, bus.Memory, 0x200, program.Length);
            var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
            ConfigureWorkload(cpu, bus, workload);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            var consumed = 0;
            var instructionCalls = 0;
            while (consumed < cycles)
            {
                consumed += cpu.StepBatch(cycles - consumed, out var halted);
                instructionCalls++;
                if (halted) throw new InvalidOperationException($"{workload} halted before budget.");
            }
            clock.Stop();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var guestInstructions = CountGuestInstructions(workload, unchecked((uint)cpu.GetRegister("EIP")), unchecked((uint)cpu.GetRegister("EAX")));
            if (guestInstructions == 0) throw new InvalidOperationException($"{workload} instruction count was not measurable.");
            if (run < warmupRuns) continue;
            var sample = run - warmupRuns;
            medianSamples[sample] = clock.Elapsed.TotalSeconds;
            best = Math.Min(best, medianSamples[sample]);
            instructionRates[sample] = guestInstructions / medianSamples[sample] / 1e6;
            allocated = Math.Min(allocated, bytes);
            if (workload is "register-alu-jcc" or "flat32-protected")
            {
                if (cpu.GetRegister("EAX") <= 1) throw new InvalidOperationException($"{workload} did not execute its loop.");
            }
            else if (ReadUInt32(bus.Memory, 0x300) != (uint)cpu.GetRegister("EAX"))
            {
                throw new InvalidOperationException($"{workload} did not store the final accumulator.");
            }
            output.WriteLine($"{workload} run {sample + 1}: {clock.Elapsed.TotalMilliseconds:F1} ms; {consumed / clock.Elapsed.TotalSeconds / 1e6:F2} M cyc/s; {guestInstructions / clock.Elapsed.TotalSeconds / 1e6:F2} M instr/s; {instructionCalls} StepBatch calls; EIP={cpu.GetRegister("EIP"):X8}; bytes={bytes}");
        }
        Array.Sort(medianSamples);
        Array.Sort(instructionRates);
        output.WriteLine($"{workload}: best {best * 1000:F1} ms; median {medianSamples[2] * 1000:F1} ms; {cycles / best / 1e6:F2} M cyc/s; {instructionRates[^1]:F2} M instr/s best/{instructionRates[2]:F2} M instr/s med; {allocated} B");
    }

    [Theory]
    [InlineData("register-alu-jcc", new byte[] { 0x40, 0x75, 0xFD })]
    [InlineData("ram32-real", new byte[] { 0x66, 0xA1, 0x00, 0x03, 0x66, 0x40, 0x66, 0xA3, 0x00, 0x03, 0xEB, 0xF4 })]
    [InlineData("v86-paged", new byte[] { 0xA1, 0x00, 0x03, 0x40, 0xA3, 0x00, 0x03, 0xEB, 0xF6 })]
    [InlineData("flat32-protected", new byte[] { 0x40, 0x75, 0xFD })]
    public void Step_And_StepBatch_SameWorkload_ShouldReportBestOfFive(string workload, byte[] program)
    {
        const int cycles = 2_000_000;
        const int warmupRuns = 5;
        var stepTimes = new double[5];
        var batchTimes = new double[5];
        var stepAllocations = new long[5];
        var batchAllocations = new long[5];
        BenchmarkResult? expected = null;

        for (var run = 0; run < warmupRuns + stepTimes.Length; run++)
        {
            var step = RunComparisonSample(workload, program, cycles, useBatch: false);
            var batch = RunComparisonSample(workload, program, cycles, useBatch: true);
            Assert.Equal(step.Eip, batch.Eip);
            Assert.Equal(step.Eax, batch.Eax);
            Assert.Equal(step.StoredValue, batch.StoredValue);
            Assert.Equal(step.ConsumedCycles, batch.ConsumedCycles);
            if (expected is not null)
            {
                Assert.Equal(expected.Eip, step.Eip);
                Assert.Equal(expected.Eax, step.Eax);
                Assert.Equal(expected.StoredValue, step.StoredValue);
                Assert.Equal(expected.ConsumedCycles, step.ConsumedCycles);
            }
            expected = step;
            if (run < warmupRuns) continue;

            var sample = run - warmupRuns;
            stepTimes[sample] = step.Seconds;
            batchTimes[sample] = batch.Seconds;
            stepAllocations[sample] = step.AllocatedBytes;
            batchAllocations[sample] = batch.AllocatedBytes;
        }

        Array.Sort(stepTimes);
        Array.Sort(batchTimes);
        Array.Sort(stepAllocations);
        Array.Sort(batchAllocations);
        var guestInstructions = CountGuestInstructions(workload, expected!.Eip, expected.Eax);
        output.WriteLine($"{workload}: Step best/median={stepTimes[0] * 1000:F1}/{stepTimes[2] * 1000:F1} ms, {expected.ConsumedCycles / stepTimes[0] / 1e6:F2}/{expected.ConsumedCycles / stepTimes[2] / 1e6:F2} M cyc/s, {guestInstructions / stepTimes[0] / 1e6:F2}/{guestInstructions / stepTimes[2] / 1e6:F2} M instr/s; StepBatch best/median={batchTimes[0] * 1000:F1}/{batchTimes[2] * 1000:F1} ms, {expected.ConsumedCycles / batchTimes[0] / 1e6:F2}/{expected.ConsumedCycles / batchTimes[2] / 1e6:F2} M cyc/s, {guestInstructions / batchTimes[0] / 1e6:F2}/{guestInstructions / batchTimes[2] / 1e6:F2} M instr/s; ratio median={stepTimes[2] / batchTimes[2]:F2}x; allocations min={stepAllocations[0]}/{batchAllocations[0]} B; cycles={expected.ConsumedCycles}; EIP={expected.Eip:X8}; EAX={expected.Eax:X8}");
    }

    [Fact]
    public void StepSlice_RepMovsd_ShouldReportBestOfFive()
    {
        const uint iterations = 500_000;
        const int repetitions = 128;
        const uint sourceAddress = 0x100000;
        const uint destinationAddress = 0x500000;
        const int cycleBudget = 7 * (int)iterations;
        var samples = new RepBenchmarkResult[5];

        _ = RunRepMovsdSample(iterations, repetitions, sourceAddress, destinationAddress, cycleBudget);
        for (var run = 0; run < samples.Length; run++)
            samples[run] = RunRepMovsdSample(iterations, repetitions, sourceAddress, destinationAddress, cycleBudget);

        Array.Sort(samples, static (left, right) => left.Seconds.CompareTo(right.Seconds));
        var best = samples[0];
        var median = samples[2];
        var totalIterations = (long)iterations * repetitions;
        output.WriteLine($"REP MOVSD {totalIterations:N0} dwords ({iterations:N0} x {repetitions}): best/median={best.Seconds * 1000:F1}/{median.Seconds * 1000:F1} ms; {totalIterations / best.Seconds / 1e6:F2}/{totalIterations / median.Seconds / 1e6:F2} M iterations/s; {totalIterations * 4d / best.Seconds / 1e6:F2}/{totalIterations * 4d / median.Seconds / 1e6:F2} MB copied/s; {best.Cycles / best.Seconds / 1e6:F2}/{median.Cycles / median.Seconds / 1e6:F2} M cyc/s; min allocations={samples.Min(static sample => sample.AllocatedBytes)} B; cycles={best.Cycles}; ECX={best.Ecx}; ESI={best.Esi:X8}; EDI={best.Edi:X8}");
    }

    [Fact]
    public void RepMovsd_DenseRamFastPath_ShouldResumeAtBudgetBoundary()
    {
        var bus = new BenchmarkBus();
        bus.Memory[0x200] = 0xF3;
        bus.Memory[0x201] = 0xA5;
        var cpu = CreateRepMovsdCpu(bus, 0x1000, 0x2000, 20);
        for (var index = 0; index < 20; index++)
            WriteUInt32(bus.Memory, 0x1000 + index * 4, 0x48600000u + (uint)index);

        var first = cpu.StepSlice(70);

        Assert.Equal(68, first.Cycles);
        Assert.True(cpu.IsInstructionSliceContinuation);
        Assert.Equal(10u, cpu.State.ECX);
        Assert.Equal(0x1000u + 40, cpu.State.ESI);
        Assert.Equal(0x2000u + 40, cpu.State.EDI);
        Assert.Equal(0x200u, cpu.State.EIP);
        for (var index = 0; index < 10; index++)
            Assert.Equal(0x48600000u + (uint)index, ReadUInt32(bus.Memory, 0x2000 + index * 4));
        Assert.Equal(0u, ReadUInt32(bus.Memory, 0x2000 + 10 * 4));

        var second = cpu.StepSlice(70);

        Assert.Equal(68, second.Cycles);
        Assert.False(cpu.IsInstructionSliceContinuation);
        Assert.Equal(0u, cpu.State.ECX);
        Assert.Equal(0x1000u + 80, cpu.State.ESI);
        Assert.Equal(0x2000u + 80, cpu.State.EDI);
        Assert.Equal(0x202u, cpu.State.EIP);
        for (var index = 0; index < 20; index++)
            Assert.Equal(0x48600000u + (uint)index, ReadUInt32(bus.Memory, 0x2000 + index * 4));
    }

    [Fact]
    public void RepMovsd_DenseRamOverlap_ShouldKeepForwardCopySemantics()
    {
        var bus = new BenchmarkBus();
        bus.Memory[0x200] = 0xF3;
        bus.Memory[0x201] = 0xA5;
        const uint source = 0x300000;
        const uint destination = source + 4;
        var cpu = CreateRepMovsdCpu(bus, source, destination, 4);
        for (var index = 0; index < 4; index++)
            WriteUInt32(bus.Memory, (int)source + index * 4, (uint)index + 1);

        var result = cpu.StepSlice(28);

        Assert.Equal(26, result.Cycles);
        Assert.False(cpu.IsInstructionSliceContinuation);
        Assert.Equal(0u, cpu.State.ECX);
        Assert.Equal(source + 16, cpu.State.ESI);
        Assert.Equal(destination + 16, cpu.State.EDI);
        for (var index = 0; index < 4; index++)
            Assert.Equal(1u, ReadUInt32(bus.Memory, (int)destination + index * 4));
    }

    [Fact]
    public void RepMovsd_DenseRamWithDirectionFlag_ShouldUseReverseElementOrder()
    {
        var bus = new BenchmarkBus();
        bus.Memory[0x200] = 0xF3;
        bus.Memory[0x201] = 0xA5;
        const uint source = 0x30100C;
        const uint destination = 0x30200C;
        var cpu = CreateRepMovsdCpu(bus, source, destination, 4, eflags: 0x402);
        for (var index = 0; index < 4; index++)
            WriteUInt32(bus.Memory, (int)source - index * 4, (uint)index + 1);

        var result = cpu.StepSlice(28);

        Assert.Equal(26, result.Cycles);
        Assert.False(cpu.IsInstructionSliceContinuation);
        Assert.Equal(0u, cpu.State.ECX);
        Assert.Equal(source - 16, cpu.State.ESI);
        Assert.Equal(destination - 16, cpu.State.EDI);
        for (var index = 0; index < 4; index++)
            Assert.Equal((uint)index + 1, ReadUInt32(bus.Memory, (int)destination - index * 4));
    }

    [Fact]
    public void RepMovsd_PagedCrossPage_ShouldUseFallback()
    {
        var bus = new BenchmarkBus();
        bus.Memory[0x200] = 0xF3;
        bus.Memory[0x201] = 0xA5;
        var cpu = CreateRepMovsdCpu(bus, 0x1FFE, 0x3FFE, 2);
        cpu.State.CR3 = 0x1000;
        cpu.State.CR0 = 0x80000001;
        WriteUInt32(bus.Memory, 0x1000, 0x2007);
        WriteUInt32(bus.Memory, 0x2000, 0x00000007);
        WriteUInt32(bus.Memory, 0x2004, 0x00005007);
        WriteUInt32(bus.Memory, 0x2008, 0x00009007);
        WriteUInt32(bus.Memory, 0x200C, 0x00007007);
        WriteUInt32(bus.Memory, 0x2010, 0x0000A007);
        bus.Memory[0x5FFE] = 0x78;
        bus.Memory[0x5FFF] = 0x56;
        bus.Memory[0x9000] = 0x34;
        bus.Memory[0x9001] = 0x12;
        WriteUInt32(bus.Memory, 0x9002, 0x90ABCDEF);

        var result = cpu.StepSlice(14);

        Assert.Equal(12, result.Cycles);
        Assert.Null(cpu.LastFaultVector);
        Assert.Equal(0u, cpu.State.ECX);
        Assert.Equal(0x2006u, cpu.State.ESI);
        Assert.Equal(0x4006u, cpu.State.EDI);
        Assert.Equal(0x202u, cpu.State.EIP);
        Assert.Equal(0x78, bus.Memory[0x7FFE]);
        Assert.Equal(0x56, bus.Memory[0x7FFF]);
        Assert.Equal(0x34, bus.Memory[0xA000]);
        Assert.Equal(0x12, bus.Memory[0xA001]);
        Assert.Equal(0x90ABCDEFu, ReadUInt32(bus.Memory, 0xA002));
    }

    private static Cpu80386 CreateRepMovsdCpu(BenchmarkBus bus, uint source, uint destination, uint count, uint eflags = 0x202)
    {
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
        ConfigureWorkload(cpu, bus, "flat32-protected");
        cpu.State.DS = 0x10;
        cpu.State.DsCache = new(0x10, 0, uint.MaxValue, 0x93, true, true, true);
        cpu.State.ES = 0x18;
        cpu.State.EsCache = new(0x18, 0, uint.MaxValue, 0x93, true, true, true);
        cpu.State.EIP = 0x200;
        cpu.State.ESI = source;
        cpu.State.EDI = destination;
        cpu.State.ECX = count;
        cpu.State.RawEflags = eflags;
        return cpu;
    }

    private static RepBenchmarkResult RunRepMovsdSample(uint iterations, int repetitions, uint sourceAddress, uint destinationAddress, int cycleBudget)
    {
        var bus = new BenchmarkBus();
        var source = bus.Memory.AsSpan((int)sourceAddress, checked((int)iterations * 4));
        for (var index = 0; index < iterations; index++)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(source.Slice(index * 4), 0x48600000u + (uint)index);
        byte[] program = [0xF3, 0xA5];
        Array.Copy(program, 0, bus.Memory, 0x200, program.Length);
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
        ConfigureWorkload(cpu, bus, "flat32-protected");
        cpu.State.DS = 0x10;
        cpu.State.DsCache = new(0x10, 0, uint.MaxValue, 0x93, true, true, true);
        cpu.State.ES = 0x18;
        cpu.State.EsCache = new(0x18, 0, uint.MaxValue, 0x93, true, true, true);
        cpu.SetRegister("EIP", 0x200);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var clock = new Stopwatch();
        var consumedCycles = 0L;
        for (var repeat = 0; repeat < repetitions; repeat++)
        {
            cpu.State.EIP = 0x200;
            cpu.State.ECX = iterations;
            cpu.State.ESI = sourceAddress;
            cpu.State.EDI = destinationAddress;
            clock.Start();
            var result = cpu.StepSlice(cycleBudget);
            clock.Stop();
            consumedCycles += result.Cycles;

            if (result.Halted || cpu.LastFaultVector is not null || result.Cycles < cycleBudget - 8 || result.Cycles > cycleBudget
                || consumedCycles != cpu.TotalCycles || cpu.State.ECX != 0
                || cpu.State.ESI != sourceAddress + iterations * 4 || cpu.State.EDI != destinationAddress + iterations * 4
                || cpu.State.EIP != 0x202)
                throw new InvalidOperationException($"REP MOVSD mismatch: cycles={result.Cycles}; EIP={cpu.State.EIP:X8}; ECX={cpu.State.ECX}; fault={cpu.LastFaultVector}:{cpu.LastFaultMessage}; shutdown={cpu.Shutdown}");
        }
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(source.SequenceEqual(bus.Memory.AsSpan((int)destinationAddress, source.Length)));
        Assert.False(cpu.Shutdown);

        return new RepBenchmarkResult(clock.Elapsed.TotalSeconds, allocatedBytes, consumedCycles,
            unchecked((uint)cpu.GetRegister("ECX")), unchecked((uint)cpu.GetRegister("ESI")), unchecked((uint)cpu.GetRegister("EDI")));
    }

    private sealed record RepBenchmarkResult(double Seconds, long AllocatedBytes, long Cycles, uint Ecx, uint Esi, uint Edi);

    private static BenchmarkResult RunComparisonSample(string workload, byte[] program, int cycleBudget, bool useBatch)
    {
        var bus = new BenchmarkBus();
        Array.Copy(program, 0, bus.Memory, 0x200, program.Length);
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
        ConfigureWorkload(cpu, bus, workload);
        var startCycles = cpu.TotalCycles;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        while (cpu.TotalCycles - startCycles < cycleBudget)
        {
            if (useBatch)
            {
                cpu.StepBatch(cycleBudget - (int)(cpu.TotalCycles - startCycles), out var halted);
                if (halted) throw new InvalidOperationException($"{workload} halted before budget.");
            }
            else
            {
                cpu.Step();
                if (cpu.State.Halted) throw new InvalidOperationException($"{workload} halted before budget.");
            }
        }
        clock.Stop();
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        return new BenchmarkResult(clock.Elapsed.TotalSeconds, allocatedBytes, cpu.TotalCycles - startCycles,
            unchecked((uint)cpu.GetRegister("EIP")), unchecked((uint)cpu.GetRegister("EAX")), ReadUInt32(bus.Memory, 0x300));
    }

    private sealed record BenchmarkResult(double Seconds, long AllocatedBytes, long ConsumedCycles, uint Eip, uint Eax, uint StoredValue);

    private static long CountGuestInstructions(string workload, uint eip, uint eax)
    {
        if (workload is "register-alu-jcc" or "flat32-protected")
        {
            var accumulator = workload == "register-alu-jcc" ? (ushort)eax : eax;
            var increments = accumulator - 1;
            return (long)increments * 2 - (eip == 0x201 ? 1 : 0);
        }

        if (workload == "ram32-real")
        {
            var completedIncrements32 = eax - 1;
            return eip switch
            {
                0x200 => (long)completedIncrements32 * 4,
                0x204 => (long)completedIncrements32 * 4 + 1,
                0x206 => (long)completedIncrements32 * 4 + 2,
                0x20A => (long)completedIncrements32 * 4 + 3,
                _ => throw new InvalidOperationException($"Nieznany EIP końcowy dla workloadu {workload}: {eip:X8}.")
            };
        }

        var accumulator16 = (ushort)eax;
        var completedIncrements = accumulator16 - 1;
        return eip switch
        {
            0x1FF => (long)completedIncrements * 5 - 1,
            0x200 => (long)completedIncrements * 5,
            0x203 => (long)completedIncrements * 5 + 1,
            0x204 => (long)completedIncrements * 5 - 3,
            0x207 => (long)completedIncrements * 5 - 2,
            _ => throw new InvalidOperationException($"Nieznany EIP końcowy dla workloadu {workload}: {eip:X8}.")
        };
    }

    private static void ConfigureWorkload(Cpu80386 cpu, BenchmarkBus bus, string workload)
    {
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EAX", 1);
        cpu.SetRegister("EBX", 1);
        cpu.SetRegister("ECX", 1);
        if (workload == "v86-paged")
        {
            cpu.State.CS = 0;
            cpu.State.CsCache = new(0, 0, 0xFFFF, 0x9B, false, false, true);
            cpu.State.DS = cpu.State.ES = cpu.State.SS = 0;
            cpu.State.DsCache = cpu.State.EsCache = cpu.State.SsCache = new(0, 0, 0xFFFF, 0x93, false, false, true);
            cpu.SetRegister("CR3", 0x1000);
            cpu.SetRegister("CR0", 0x80000001);
            cpu.SetRegister("EFLAGS", 0x20202);
            WriteUInt32(bus.Memory, 0x1000, 0x2007);
            WriteUInt32(bus.Memory, 0x2000, 0x00000007);
            WriteUInt32(bus.Memory, 0x2004, 0x00001007);
        }
        else if (workload == "ram32-real")
        {
            WriteUInt32(bus.Memory, 0x300, 1);
        }
        else if (workload == "flat32-protected")
        {
            WriteUInt64(bus.Memory, 0x1008, 0x00CF9A000000FFFF);
            cpu.State.GdtrBase = 0x1000;
            cpu.State.GdtrLimit = 0x1F;
            cpu.SetRegister("CR0", 1);
            cpu.State.CS = 8;
            cpu.State.CsCache = new(8, 0, 0xFFFFFFFF, 0x9B, true, true, true);
        }
    }

#if DEBUG
    [Fact]
    public void StepBatch_DebugFallbackDiagnostics_ShouldReportExistingWorkloads()
    {
        (string Name, byte[] Program)[] workloads =
        [
            ("register-alu-jcc", [0x40, 0x75, 0xFD]),
            ("ram32-real", [0x66, 0xA1, 0x00, 0x03, 0x66, 0x40, 0x66, 0xA3, 0x00, 0x03, 0xEB, 0xF4]),
            ("v86-paged", [0xA1, 0x00, 0x03, 0x40, 0xA3, 0x00, 0x03, 0xEB, 0xF6]),
            ("flat32-protected", [0x40, 0x75, 0xFD])
        ];
        foreach (var workload in workloads)
        {
            var bus = new BenchmarkBus();
            Array.Copy(workload.Program, 0, bus.Memory, 0x200, workload.Program.Length);
            var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
            ConfigureWorkload(cpu, bus, workload.Name);
            cpu.StepBatch(20_000, out var halted);
            var topFallbacks = Enumerable.Range(0, cpu.DebugDecodeFallbacks.Length)
                .Where(opcode => cpu.DebugDecodeFallbacks[opcode] != 0)
                .OrderByDescending(opcode => cpu.DebugDecodeFallbacks[opcode])
                .Take(8)
                .Select(opcode => $"{opcode:X2}:{cpu.DebugDecodeFallbacks[opcode]}");
            output.WriteLine($"{workload.Name}: halt={halted}; cycles={cpu.TotalCycles}; EIP={cpu.GetRegister("EIP"):X8}; mode-ineligible={cpu.DebugIneligibleFallbacks}; decode fallback opcode/count={string.Join(", ", topFallbacks)}");
        }
    }
#endif

    private static void WriteUInt32(byte[] memory, int address, uint value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(address), value);

    private static uint ReadUInt32(byte[] memory, int address) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(memory.AsSpan(address));

    private static void WriteUInt64(byte[] memory, int address, ulong value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(memory.AsSpan(address), value);

    [Fact]
    public void Step_LoopWithBswap_ShouldAllocateNothingAndReportThroughput()
    {
        var bus = new FlatBus();
        // 0000:0200: BSWAP EAX; INC AX; JMP 0200.
        byte[] program = [0x66, 0x0F, 0xC8, 0x40, 0xEB, 0xFA];
        for (var index = 0; index < program.Length; index++) bus.Memory[0x200 + index] = program[index];
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x200);

        for (var warmup = 0; warmup < 10_000; warmup++) cpu.Step();

        const int steps = 4_000_000;
        var best = double.MaxValue;
        var allocated = long.MaxValue;
        var clock = new Stopwatch();
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            for (var step = 0; step < steps; step++) cpu.Step();
            clock.Stop();
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            best = Math.Min(best, clock.Elapsed.TotalSeconds);
        }

        output.WriteLine($"80486DX BSWAP/INC/JMP {steps:N0} kroków (najlepszy z 5): {best * 1000:F1} ms, {steps / best / 1e6:F2} M kroków/s, alokacje {allocated} B");
        Assert.Equal(0, allocated);
    }

    private sealed class FlatBus : IBus
    {
        public readonly byte[] Memory = new byte[0x1000000];
        public byte Read(uint address) => Memory[address & 0xFFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFFF] = value;
    }

    private sealed class BenchmarkBus : IDirectRamBus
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
            var page = physicalPage & 0xFFFFF000u;
            if ((ulong)page + 0x1000 <= (uint)Memory.Length)
            {
                buffer = Memory;
                pageOffset = (int)page;
                return true;
            }
            buffer = null!;
            pageOffset = 0;
            return false;
        }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
