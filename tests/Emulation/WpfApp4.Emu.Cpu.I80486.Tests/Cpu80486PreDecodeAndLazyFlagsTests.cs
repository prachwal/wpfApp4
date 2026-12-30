using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486PreDecodeAndLazyFlagsTests
{
    private static readonly string[] DifferentialRegisterNames = ["EAX", "EBX", "ECX", "EDX", "ESI", "EDI", "EBP", "ESP"];

    [Fact]
    public void StepBatch_ShouldMatchStepForDeterministicRegisterAndMemorySequence()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program =
        [
            0xB8, 0x34, 0x12,             // MOV AX,1234
            0xBB, 0x02, 0x00,             // MOV BX,2
            0x01, 0xD8,                   // ADD AX,BX
            0x89, 0x06, 0x00, 0x03,       // MOV [0300],AX
            0xF7, 0xD0,                   // NOT AX
            0x40,                         // INC AX
            0xF4                          // HLT
        ];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("DS", 0); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("DS", 0); batchCpu.SetRegister("EIP", 0x200);

        var stepHalted = false;
        for (var index = 0; index < 32 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        var batchCycles = batchCpu.StepBatch(500, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepCpu.GetRegister("EAX"), batchCpu.GetRegister("EAX"));
        Assert.Equal(stepCpu.GetRegister("EBX"), batchCpu.GetRegister("EBX"));
        Assert.Equal(stepCpu.GetRegister("ESP"), batchCpu.GetRegister("ESP"));
        Assert.Equal(stepCpu.GetRegister("CS"), batchCpu.GetRegister("CS"));
        Assert.Equal(stepCpu.GetRegister("DS"), batchCpu.GetRegister("DS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
        Assert.Equal(stepCpu.TotalCycles, batchCycles);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepForSeededRegisterSequence()
    {
        var random = new Random(0x486);
        var program = new List<byte>();
        for (var index = 0; index < 96; index++)
        {
            var destination = random.Next(8);
            if (random.Next(2) == 0)
            {
                var immediate = (ushort)random.Next(ushort.MaxValue + 1);
                program.Add((byte)(0xB8 + destination));
                program.Add((byte)immediate);
                program.Add((byte)(immediate >> 8));
            }
            else
            {
                var source = random.Next(8);
                program.Add(0x01);
                program.Add((byte)(0xC0 | (source << 3) | destination));
            }
        }
        program.Add(0xF4);

        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        program.CopyTo(stepBus.Memory, 0x200);
        program.CopyTo(batchBus.Memory, 0x200);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0x200);

        var stepHalted = false;
        for (var index = 0; index < 128 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        var batchCycles = batchCpu.StepBatch(10_000, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        foreach (var register in DifferentialRegisterNames)
            Assert.Equal(stepCpu.GetRegister(register), batchCpu.GetRegister(register));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
        Assert.Equal(stepCpu.TotalCycles, batchCycles);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepWhenInstructionRaisesInvalidOpcodeFault()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        stepBus.Memory[0x200] = batchBus.Memory[0x200] = 0x0F;
        stepBus.Memory[0x201] = batchBus.Memory[0x201] = 0xA2; // CPUID is unavailable on 80486DX.
        stepBus.Memory[0x300] = batchBus.Memory[0x300] = 0xF4;
        stepBus.Memory[6 * 4] = batchBus.Memory[6 * 4] = 0x00;
        stepBus.Memory[6 * 4 + 1] = batchBus.Memory[6 * 4 + 1] = 0x03;
        stepBus.Memory[6 * 4 + 2] = batchBus.Memory[6 * 4 + 2] = 0x00;
        stepBus.Memory[6 * 4 + 3] = batchBus.Memory[6 * 4 + 3] = 0x00;
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("SS", 0); stepCpu.SetRegister("SP", 0x8000); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("SS", 0); batchCpu.SetRegister("SP", 0x8000); batchCpu.SetRegister("EIP", 0x200);

        stepCpu.Step();
        var stepFault = stepCpu.LastFaultVector;
        batchCpu.StepBatch(500, out var batchHalted);
        var batchFault = batchCpu.LastFaultVector;
        var stepHalted = false;
        for (var index = 0; index < 8 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        for (var index = 0; index < 8 && !batchHalted; index++) batchCpu.StepBatch(500, out batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal((byte)6, stepFault);
        Assert.Equal(stepFault, batchFault);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepForInstructionCrossingCodePageBoundary()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0xB8, 0x34, 0x12, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0xFFE, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0xFFE, program.Length);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0xFFE);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0xFFE);

        var stepHalted = false;
        for (var index = 0; index < 8 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        batchCpu.StepBatch(100, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EAX"), batchCpu.GetRegister("EAX"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldRevalidateCodeAfterDirectRamMutation()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0xB8, 0x01, 0x00, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0x200);

        stepCpu.Step();
        batchCpu.StepBatch(1, out var firstBatchHalted);
        Assert.False(firstBatchHalted);
        stepBus.Memory[0x201] = 0x02;
        batchBus.Memory[0x201] = 0x02;
        stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("EIP", 0x200);
        stepCpu.Step();
        var stepHalted = stepCpu.Step().Halted;
        batchCpu.StepBatch(100, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(2, stepCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EAX"), batchCpu.GetRegister("EAX"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldRespectBudgetAtInstructionBoundary()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0x40, 0x40, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0x200);

        stepCpu.Step();
        var cycles = batchCpu.StepBatch(1, out var halted);

        Assert.False(halted);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(1, stepCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.GetRegister("AX"), batchCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.TotalCycles, cycles);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepWhenNmiIsPending()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0x90, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        stepBus.Memory[8] = batchBus.Memory[8] = 0x00;
        stepBus.Memory[9] = batchBus.Memory[9] = 0x03;
        stepBus.Memory[10] = batchBus.Memory[10] = 0x00;
        stepBus.Memory[11] = batchBus.Memory[11] = 0x00;
        stepBus.Memory[0x300] = batchBus.Memory[0x300] = 0x40; // INC AX
        stepBus.Memory[0x301] = batchBus.Memory[0x301] = 0xCF; // IRET
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("SS", 0); stepCpu.SetRegister("SP", 0x8000); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("SS", 0); batchCpu.SetRegister("SP", 0x8000); batchCpu.SetRegister("EIP", 0x200);
        stepCpu.RaiseNmi();
        batchCpu.RaiseNmi();

        var stepHalted = false;
        for (var index = 0; index < 16 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        batchCpu.StepBatch(500, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(1, stepCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepWhenMaskableInterruptIsPending()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0x90, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        stepBus.Memory[0x80] = batchBus.Memory[0x80] = 0x00;
        stepBus.Memory[0x81] = batchBus.Memory[0x81] = 0x03;
        stepBus.Memory[0x82] = batchBus.Memory[0x82] = 0x00;
        stepBus.Memory[0x83] = batchBus.Memory[0x83] = 0x00;
        stepBus.Memory[0x300] = batchBus.Memory[0x300] = 0x40; // INC AX
        stepBus.Memory[0x301] = batchBus.Memory[0x301] = 0xCF; // IRET
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("SS", 0); stepCpu.SetRegister("SP", 0x8000); stepCpu.SetRegister("EIP", 0x200); stepCpu.SetRegister("EFLAGS", 0x202);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("SS", 0); batchCpu.SetRegister("SP", 0x8000); batchCpu.SetRegister("EIP", 0x200); batchCpu.SetRegister("EFLAGS", 0x202);
        stepCpu.RaiseMaskableInterrupt(0x20);
        batchCpu.RaiseMaskableInterrupt(0x20);

        var stepHalted = false;
        for (var index = 0; index < 16 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        var batchHalted = false;
        for (var index = 0; index < 16 && !batchHalted; index++) batchCpu.StepBatch(500, out batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(1, stepCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepWhenHltIsTheFirstInstruction()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        stepBus.Memory[0x200] = batchBus.Memory[0x200] = 0xF4;
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0x200);

        var stepResult = stepCpu.Step();
        var batchCycles = batchCpu.StepBatch(100, out var batchHalted);

        Assert.True(stepResult.Halted);
        Assert.True(batchHalted);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepCpu.TotalCycles, batchCycles);
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldRefreshCodeMappingWhenA20Changes()
    {
        var stepBus = new A20Bus();
        var batchBus = new A20Bus();
        byte[] disabledCode = [0xB8, 0x01, 0x00, 0xF4];
        byte[] enabledCode = [0xB8, 0x02, 0x00, 0xF4];
        Array.Copy(disabledCode, 0, stepBus.Memory, 0, disabledCode.Length);
        Array.Copy(disabledCode, 0, batchBus.Memory, 0, disabledCode.Length);
        Array.Copy(enabledCode, 0, stepBus.Memory, 0x100000, enabledCode.Length);
        Array.Copy(enabledCode, 0, batchBus.Memory, 0x100000, enabledCode.Length);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0xFFFF); stepCpu.SetRegister("EIP", 0x10);
        batchCpu.SetRegister("CS", 0xFFFF); batchCpu.SetRegister("EIP", 0x10);

        stepCpu.Step();
        batchCpu.StepBatch(1, out var firstBatchHalted);
        Assert.False(firstBatchHalted);
        stepBus.A20Enabled = batchBus.A20Enabled = true;
        stepCpu.SetRegister("EIP", 0x10);
        batchCpu.SetRegister("EIP", 0x10);
        stepCpu.Step();
        var stepHalted = stepCpu.Step().Halted;
        batchCpu.StepBatch(100, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(2, stepCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepAfterRestoreAndDirectCodeMutation()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0xB8, 0x01, 0x00, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0x200);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0x200);
        var stepSnapshot = stepCpu.Capture();
        var batchSnapshot = batchCpu.Capture();

        stepCpu.Step();
        batchCpu.StepBatch(1, out _);
        stepBus.Memory[0x201] = 0x02;
        batchBus.Memory[0x201] = 0x02;
        stepCpu.Restore(stepSnapshot);
        batchCpu.Restore(batchSnapshot);
        var stepHalted = false;
        for (var index = 0; index < 8 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        batchCpu.StepBatch(100, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(2, stepCpu.GetRegister("AX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Theory]
    [InlineData(0x00000102u, true)]
    [InlineData(0x00010002u, false)]
    public void StepBatch_ShouldMatchStepForTrapAndResumeFlags(uint flags, bool expectDebugTrap)
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0x90, 0xF4];
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        stepBus.Memory[4] = batchBus.Memory[4] = 0x00;
        stepBus.Memory[5] = batchBus.Memory[5] = 0x03;
        stepBus.Memory[6] = batchBus.Memory[6] = 0x00;
        stepBus.Memory[7] = batchBus.Memory[7] = 0x00;
        stepBus.Memory[0x300] = batchBus.Memory[0x300] = 0xF4;
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("SS", 0); stepCpu.SetRegister("SP", 0x8000); stepCpu.SetRegister("EIP", 0x200); stepCpu.SetRegister("EFLAGS", flags);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("SS", 0); batchCpu.SetRegister("SP", 0x8000); batchCpu.SetRegister("EIP", 0x200); batchCpu.SetRegister("EFLAGS", flags);

        var stepHalted = false;
        for (var index = 0; index < 8 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        batchCpu.StepBatch(500, out var batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(expectDebugTrap ? 0x301 : 0x202, stepCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldRespectStiInterruptShadow()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] program = [0xFB, 0x40, 0xF4]; // STI; INC AX; HLT
        Array.Copy(program, 0, stepBus.Memory, 0x200, program.Length);
        Array.Copy(program, 0, batchBus.Memory, 0x200, program.Length);
        stepBus.Memory[0x80] = batchBus.Memory[0x80] = 0x00;
        stepBus.Memory[0x81] = batchBus.Memory[0x81] = 0x03;
        stepBus.Memory[0x82] = batchBus.Memory[0x82] = 0x00;
        stepBus.Memory[0x83] = batchBus.Memory[0x83] = 0x00;
        stepBus.Memory[0x300] = batchBus.Memory[0x300] = 0x43; // INC BX
        stepBus.Memory[0x301] = batchBus.Memory[0x301] = 0xCF; // IRET
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("SS", 0); stepCpu.SetRegister("SP", 0x8000); stepCpu.SetRegister("EIP", 0x200); stepCpu.SetRegister("EFLAGS", 2);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("SS", 0); batchCpu.SetRegister("SP", 0x8000); batchCpu.SetRegister("EIP", 0x200); batchCpu.SetRegister("EFLAGS", 2);
        stepCpu.RaiseMaskableInterrupt(0x20);
        batchCpu.RaiseMaskableInterrupt(0x20);

        var stepHalted = false;
        for (var index = 0; index < 16 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        var batchHalted = false;
        for (var index = 0; index < 16 && !batchHalted; index++) batchCpu.StepBatch(500, out batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(1, stepCpu.GetRegister("AX"));
        Assert.Equal(1, stepCpu.GetRegister("BX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldMatchStepAtLastCodeSegmentOffset()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        stepBus.Memory[0xFFFF] = batchBus.Memory[0xFFFF] = 0x90;
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        stepCpu.SetRegister("CS", 0); stepCpu.SetRegister("EIP", 0xFFFF);
        batchCpu.SetRegister("CS", 0); batchCpu.SetRegister("EIP", 0xFFFF);

        stepCpu.Step();
        batchCpu.StepBatch(1, out var batchHalted);

        Assert.False(batchHalted);
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepCpu.GetRegister("CS"), batchCpu.GetRegister("CS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    [Fact]
    public void StepBatch_ShouldRevalidateCodeWrittenThroughPhysicalPageAlias()
    {
        var stepBus = new DirectBus();
        var batchBus = new DirectBus();
        byte[] initialInstruction = [0xB8, 0x01, 0x00, 0x00, 0x00, 0xF4];
        byte[] patchAndJump = [0xC6, 0x05, 0x01, 0x12, 0x00, 0x00, 0x02, 0xE9, 0xF4, 0xFE, 0xFF, 0xFF];
        Array.Copy(initialInstruction, 0, stepBus.Memory, 0x200, initialInstruction.Length);
        Array.Copy(initialInstruction, 0, batchBus.Memory, 0x200, initialInstruction.Length);
        Array.Copy(patchAndJump, 0, stepBus.Memory, 0x300, patchAndJump.Length);
        Array.Copy(patchAndJump, 0, batchBus.Memory, 0x300, patchAndJump.Length);
        MapAliasPage(stepBus.Memory);
        MapAliasPage(batchBus.Memory);
        var stepCpu = new Cpu80386(stepBus, new NullPorts(), Cpu80386Model.I80486DX2);
        var batchCpu = new Cpu80386(batchBus, new NullPorts(), Cpu80386Model.I80486DX2);
        ConfigurePagedFlatCpu(stepCpu);
        ConfigurePagedFlatCpu(batchCpu);

        stepCpu.Step();
        batchCpu.StepBatch(1, out var firstBatchHalted);
        Assert.False(firstBatchHalted);
        stepCpu.SetRegister("EIP", 0x300);
        batchCpu.SetRegister("EIP", 0x300);
        var stepHalted = false;
        for (var index = 0; index < 8 && !stepHalted; index++) stepHalted = stepCpu.Step().Halted;
        var batchHalted = false;
        for (var index = 0; index < 8 && !batchHalted; index++) batchCpu.StepBatch(500, out batchHalted);

        Assert.True(stepHalted);
        Assert.True(batchHalted);
        Assert.Equal(2, stepCpu.GetRegister("EAX"));
        Assert.Equal(stepCpu.TotalCycles, batchCpu.TotalCycles);
        Assert.Equal(stepCpu.GetRegister("EIP"), batchCpu.GetRegister("EIP"));
        Assert.Equal(stepCpu.GetRegister("EFLAGS"), batchCpu.GetRegister("EFLAGS"));
        Assert.Equal(stepBus.Memory, batchBus.Memory);
    }

    private static void ConfigurePagedFlatCpu(Cpu80386 cpu)
    {
        cpu.State.CS = 8;
        cpu.State.CsCache = new(8, 0, 0xFFFFFFFF, 0x9B, true, true, true);
        cpu.State.DS = 0x10;
        cpu.State.DsCache = new(0x10, 0, 0xFFFFFFFF, 0x93, true, true, true);
        cpu.State.SS = 0x10;
        cpu.State.SsCache = new(0x10, 0, 0xFFFFFFFF, 0x93, true, true, true);
        cpu.SetRegister("ESP", 0x8000);
        cpu.SetRegister("EFLAGS", 2);
        cpu.SetRegister("CR3", 0x1000);
        cpu.SetRegister("CR0", 0x80000001);
        cpu.SetRegister("EIP", 0x200);
    }

    private static void MapAliasPage(byte[] memory)
    {
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x1000), 0x2007);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x2000), 0x00000007);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x2004), 0x00000007);
    }

    [Fact]
    public void StepBatch_SelfModifyingCode_ShouldExecuteUpdatedOpcodeAndImmediateWithoutStaleCache()
    {
        var bus = new DirectBus();
        // 0000:0200:
        //   loop_start:
        //   0200: mov byte ptr [020C], 0x2C   (patch opcode at 020B? Wait: let's patch opcode+imm at 020D/020E!)
        // Layout:
        //   0200: C6 06 0F 02 2C       ; mov byte ptr [020F], 0x2C (SUB AL, imm8)
        //   0205: C6 06 10 02 03       ; mov byte ptr [0210], 0x03 (imm8 = 3)
        //   020A: EB 00                ; jmp +0 (no-op jump to stay in same loop)
        //   020C: 04 05                ; ADD AL, 5 (initially; patched on iter 1 to SUB AL, 3)
        //   020E: ... wait let's put 04 05 at 020C..020D, and patch 020C and 020D!
        // Let's make a 2-iteration loop with ECX=2:
        //   0200: 04 05                ; iter 1: ADD AL, 5 -> AL=5; iter 2 (patched to 2C 02): SUB AL, 2 -> AL=3
        //   0202: C6 06 00 02 2C       ; mov byte ptr [0200], 0x2C (SUB AL, imm8)
        //   0207: C6 06 01 02 02       ; mov byte ptr [0201], 0x02
        //   020C: 49                   ; dec cx
        //   020D: 75 F1                ; jnz 0200 (020F - 15 = 0200)
        //   020F: F4                   ; hlt
        byte[] program =
        [
            0x04, 0x05,
            0xC6, 0x06, 0x00, 0x02, 0x2C,
            0xC6, 0x06, 0x01, 0x02, 0x02,
            0x49,
            0x75, 0xF1,
            0xF4
        ];
        Array.Copy(program, 0, bus.Memory, 0x200, program.Length);

        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EAX", 0);
        cpu.SetRegister("ECX", 2);

        // First pre-warm the decode cache at 0200 with ADD AL, 5? Even without pre-warm, iter 1 caches 0200 as ADD AL, 5,
        // then patches [0200]=0x2C and [0201]=0x02, then JNZ loops back to 0200 in the SAME StepBatch!
        cpu.StepBatch(500, out var halted);

        halted.Should().BeTrue();
        cpu.GetRegister("AL").Should().Be(3);
        cpu.GetRegister("CX").Should().Be(0);
    }

    [Theory]
    [InlineData(8, 0xFFu, 0x01u, true)]
    [InlineData(8, 0x01u, 0x02u, false)]
    [InlineData(16, 0xFFFFu, 0x0001u, true)]
    [InlineData(16, 0x0001u, 0x0002u, false)]
    [InlineData(32, 0xFFFFFFFFu, 0x00000001u, true)]
    [InlineData(32, 0x00000001u, 0x00000002u, false)]
    public void LazyFlags_AddThenIncAndDec_ShouldPreserveCarryFlagInBranchAndPushfd(int width, uint left, uint right, bool expectCarry)
    {
        var bus = new DirectBus();
        // Test sequence in 32-bit default mode or with 0x66 prefix:
        // ADD reg, right; INC reg; JC +2; MOV BL, 0; JMP +2; MOV BL, 1; PUSHFD; POP EDX;
        // SUB reg, right; DEC reg; JC +...; HLT
        byte[] code = width switch
        {
            8 =>
            [
                0x04, (byte)right,       // add al, right
                0xFE, 0xC0,              // inc al
                0x72, 0x04,              // jc taken (+4)
                0xB3, 0x00,              // mov bl, 0
                0xEB, 0x02,              // jmp done
                0xB3, 0x01,              // mov bl, 1
                0x66, 0x9C,              // pushfd
                0x66, 0x5A,              // pop edx
                0xF4                     // hlt
            ],
            16 =>
            [
                0x05, (byte)right, (byte)(right >> 8), // add ax, right
                0x40,                                  // inc ax
                0x72, 0x04,                            // jc taken
                0xB3, 0x00,                            // mov bl, 0
                0xEB, 0x02,                            // jmp done
                0xB3, 0x01,                            // mov bl, 1
                0x66, 0x9C,                            // pushfd
                0x66, 0x5A,                            // pop edx
                0xF4                                   // hlt
            ],
            _ =>
            [
                0x66, 0x05, (byte)right, (byte)(right >> 8), (byte)(right >> 16), (byte)(right >> 24), // add eax, right
                0x66, 0x40,                            // inc eax
                0x72, 0x04,                            // jc taken
                0xB3, 0x00,                            // mov bl, 0
                0xEB, 0x02,                            // jmp done
                0xB3, 0x01,                            // mov bl, 1
                0x66, 0x9C,                            // pushfd
                0x66, 0x5A,                            // pop edx
                0xF4                                   // hlt
            ]
        };
        Array.Copy(code, 0, bus.Memory, 0x200, code.Length);

        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("ESP", 0x4000);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EAX", left);

        cpu.StepBatch(500, out var halted);
        halted.Should().BeTrue();
        cpu.GetRegister("BL").Should().Be(expectCarry ? 1L : 0L);
        ((cpu.GetRegister("EDX") & 1) != 0).Should().Be(expectCarry);
    }

    [Fact]
    public void LazyFlags_SubThenDec_ShouldPreserveCarryAcrossWidths()
    {
        foreach (var width in new[] { 8, 16, 32 })
        {
            var bus = new DirectBus();
            byte[] subDec = width switch
            {
                8 => [0x2C, 0x05, 0xFE, 0xC8, 0x73, 0x04, 0xB3, 0x01, 0xEB, 0x02, 0xB3, 0x00, 0x66, 0x9C, 0x66, 0x5A, 0xF4],
                16 => [0x2D, 0x05, 0x00, 0x48, 0x73, 0x04, 0xB3, 0x01, 0xEB, 0x02, 0xB3, 0x00, 0x66, 0x9C, 0x66, 0x5A, 0xF4],
                _ => [0x66, 0x2D, 0x05, 0x00, 0x00, 0x00, 0x66, 0x48, 0x73, 0x04, 0xB3, 0x01, 0xEB, 0x02, 0xB3, 0x00, 0x66, 0x9C, 0x66, 0x5A, 0xF4]
            };
            Array.Copy(subDec, 0, bus.Memory, 0x200, subDec.Length);
            var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
            cpu.SetRegister("CS", 0);
            cpu.SetRegister("SS", 0);
            cpu.SetRegister("ESP", 0x4000);
            cpu.SetRegister("EIP", 0x200);
            cpu.SetRegister("EAX", 2);

            cpu.StepBatch(500, out var halted);
            halted.Should().BeTrue();
            cpu.GetRegister("BL").Should().Be(1);
            (cpu.GetRegister("EDX") & 1).Should().Be(1);
        }
    }

    [Theory]
    [InlineData(0x24, true)]  // AND AL, 0xFF (ADD 0x0F+0x01 => AF=1)
    [InlineData(0x0C, false)] // OR AL, 0x00 (SUB 0x10-0x01 => AF=1)
    [InlineData(0x34, true)]  // XOR AL, 0x00 (ADD 0x0F+0x01 => AF=1)
    public void LazyFlags_ArithmeticThenLogic_ShouldPreserveAfAndClearCfOf(byte logicOp, bool useAdd)
    {
        var bus = new DirectBus();
        // ADD AL, 1 (with AL=0x0F -> AF=1, CF=0) or SUB AL, 1 (with AL=0x10 -> AF=1)
        // Also test when ADD sets CF=1 and OF=1 (0x7F + 0x01 => OF=1, AF=1; 0xFF + 0x0F => CF=1, AF=1)
        byte[] program =
        [
            useAdd ? (byte)0x04 : (byte)0x2C, useAdd ? (byte)0x0F : (byte)0x01, // ADD AL, 0x0F (with AL=0xFF -> CF=1, AF=1) or SUB AL, 1 (with AL=0x00 -> CF=1, AF=1)
            logicOp, 0xFF,                                                      // AND/OR/XOR AL, 0xFF
            0x66, 0x9C,                                                         // PUSHFD
            0x66, 0x5A,                                                         // POP EDX
            0xF4                                                                // HLT
        ];
        Array.Copy(program, 0, bus.Memory, 0x200, program.Length);

        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("ESP", 0x4000);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EAX", useAdd ? 0xFFu : 0x00u);

        cpu.StepBatch(500, out var halted);
        halted.Should().BeTrue();
        var eflags = (uint)cpu.GetRegister("EDX");
        (eflags & 0x10u).Should().Be(0x10u); // AF preserved
        (eflags & 0x801u).Should().Be(0u);   // CF and OF cleared
    }

    [Theory]
    [InlineData(8, 0x80u, 0x7Fu)]
    [InlineData(8, 0x7Fu, 0x80u)]
    [InlineData(8, 0x10u, 0x10u)]
    [InlineData(16, 0x8000u, 0x7FFFu)]
    [InlineData(16, 0x7FFFu, 0x8000u)]
    [InlineData(32, 0x80000000u, 0x7FFFFFFFu)]
    [InlineData(32, 0x7FFFFFFFu, 0x80000000u)]
    public void LazyFlags_CmpFollowedByAll16JccAndSetcc_ShouldMatchHardwareConditions(int width, uint left, uint right)
    {
        // Compute expected flags on a reference run where CMP materializes flags, then verify all 16 Jcc + SETcc via StepBatch!
        var refBus = new DirectBus();
        byte[] cmpOnly = width switch
        {
            8 => [0x38, 0xD8, 0xF4],       // cmp al, bl; hlt
            16 => [0x39, 0xD8, 0xF4],      // cmp ax, bx; hlt
            _ => [0x66, 0x39, 0xD8, 0xF4]  // cmp eax, ebx; hlt
        };
        Array.Copy(cmpOnly, 0, refBus.Memory, 0x200, cmpOnly.Length);
        var refCpu = new Cpu80386(refBus, new NullPorts(), Cpu80386Model.I80486DX2);
        refCpu.SetRegister("CS", 0);
        refCpu.SetRegister("EIP", 0x200);
        refCpu.SetRegister("EAX", left);
        refCpu.SetRegister("EBX", right);
        refCpu.Step();
        var flags = (uint)refCpu.GetRegister("EFLAGS");

        var of = (flags & 0x800u) != 0;
        var cf = (flags & 0x001u) != 0;
        var zf = (flags & 0x040u) != 0;
        var sf = (flags & 0x080u) != 0;
        var pf = (flags & 0x004u) != 0;
        bool[] expected =
        [
            of, !of, cf, !cf, zf, !zf, cf || zf, !cf && !zf,
            sf, !sf, pf, !pf, sf != of, sf == of, zf || sf != of, !zf && sf == of
        ];

        for (var cond = 0; cond < 16; cond++)
        {
            var bus = new DirectBus();
            var pos = 0x200;
            if (width == 8) { bus.Memory[pos++] = 0x38; bus.Memory[pos++] = 0xD8; }
            else if (width == 16) { bus.Memory[pos++] = 0x39; bus.Memory[pos++] = 0xD8; }
            else { bus.Memory[pos++] = 0x66; bus.Memory[pos++] = 0x39; bus.Memory[pos++] = 0xD8; }

            // SETcc DL (0F 90+cond C2) - preserves lazy flags too!
            bus.Memory[pos++] = 0x0F;
            bus.Memory[pos++] = (byte)(0x90 + cond);
            bus.Memory[pos++] = 0xC2;
            // Jcc +4 (70+cond 04)
            bus.Memory[pos++] = (byte)(0x70 + cond);
            bus.Memory[pos++] = 0x04;
            // MOV CL, 0; JMP +2; MOV CL, 1; HLT
            bus.Memory[pos++] = 0xB1; bus.Memory[pos++] = 0x00;
            bus.Memory[pos++] = 0xEB; bus.Memory[pos++] = 0x02;
            bus.Memory[pos++] = 0xB1; bus.Memory[pos++] = 0x01;
            bus.Memory[pos++] = 0xF4;

            var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);
            cpu.SetRegister("CS", 0);
            cpu.SetRegister("EIP", 0x200);
            cpu.SetRegister("EAX", left);
            cpu.SetRegister("EBX", right);

            cpu.StepBatch(500, out var halted);
            halted.Should().BeTrue();
            var exp = expected[cond] ? 1L : 0L;
            cpu.GetRegister("CL").Should().Be(exp, $"Jcc condition {cond} failed for width={width} left={left:X} right={right:X}");
            cpu.GetRegister("DL").Should().Be(exp, $"SETcc condition {cond} failed for width={width} left={left:X} right={right:X}");
        }
    }

    [Fact]
    public void PreDecodeCache_ModeSwitch16BitTo32Bit_ShouldNotReuseStaleDecodedInstructionAtSamePhysicalAddress()
    {
        var bus = new DirectBus();
        // Same physical address 0x200 contains: 66 01 D8 ; F4 (HLT)
        // In 16-bit real mode (D=0): 66 01 D8 is ADD EAX, EBX (32-bit operand!)
        // In 32-bit protected mode (D=1): 66 01 D8 is ADD AX, BX (16-bit operand!)
        byte[] bytes = [0x66, 0x01, 0xD8, 0xF4];
        Array.Copy(bytes, 0, bus.Memory, 0x200, bytes.Length);

        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX2);

        // 1. Run in 16-bit real mode at physical 0x200
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EAX", 0x1234FFFF);
        cpu.SetRegister("EBX", 0x00000001);
        cpu.StepBatch(500, out var halted1);
        halted1.Should().BeTrue();
        cpu.GetRegister("EAX").Should().Be(0x12350000); // 32-bit carry into upper 16 bits!

        // 2. Switch same CPU instance to 32-bit protected mode (D=1) executing at the EXACT SAME physical address 0x200!
        // Build flat 32-bit code descriptor at GDT[1] (selector 0x08) at 0x1000: base=0, limit=0xFFFFF, G=1, D=1, P=1, code rx
        ulong codeDesc = 0x00CF9A00_0000FFFFUL;
        for (var i = 0; i < 8; i++) bus.Memory[0x1008 + i] = (byte)(codeDesc >> (i * 8));
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x1F;
        cpu.SetRegister("CR0", 1); // PE=1
        cpu.State.CS = 0x08;
        cpu.State.CsCache = new(0x08, 0, 0xFFFFFFFFu, 0x9B, true, true, true);
        cpu.State.Halted = false;
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EAX", 0x1234FFFF);
        cpu.SetRegister("EBX", 0x00000001);

        cpu.StepBatch(500, out var halted2);
        halted2.Should().BeTrue();
        cpu.GetRegister("EAX").Should().Be(0x12340000); // 16-bit ADD AX, BX leaves upper 16 bits untouched!
    }

    private sealed class DirectBus : IDirectRamBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte[] DenseRam => Memory;
        public uint LowRamEnd => (uint)Memory.Length;
        public uint HighRamStart => uint.MaxValue;
        public bool A20Enabled => true;

        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;

        public bool TryGetCodePage(uint physicalPage, out byte[] buffer, out int pageOffset)
        {
            physicalPage &= 0xFFFFF000u;
            if ((ulong)physicalPage + 0x1000UL <= (uint)Memory.Length)
            {
                buffer = Memory;
                pageOffset = (int)physicalPage;
                return true;
            }
            buffer = null!;
            pageOffset = 0;
            return false;
        }
    }

    private sealed class A20Bus : IDirectRamBus
    {
        public readonly byte[] Memory = new byte[0x200000];
        public byte[] DenseRam => Memory;
        public uint LowRamEnd => 0xA0000;
        public uint HighRamStart => 0x100000;
        public bool A20Enabled { get; set; }
        public byte Read(uint address) => Memory[MapAddress(address)];
        public void Write(uint address, byte value) => Memory[MapAddress(address)] = value;
        public bool TryGetCodePage(uint physicalPage, out byte[] buffer, out int pageOffset)
        {
            var page = physicalPage & 0xFFFFF000u;
            if (!A20Enabled) page &= ~0x00100000u;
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

        private int MapAddress(uint address) => (int)(A20Enabled ? address : address & ~0x00100000u);
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
