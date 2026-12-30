using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386BlockDecodeTests
{
    private static readonly uint[] RealModeEips = [0x200, 0x201, 0x203, 0x205, 0x206];
    private static readonly ulong[] RealModeBytes = [0x90, 0x7FB0, 0xC001, 0x40, 0x48];
    private static readonly byte[] RealModeLengths = [1, 2, 2, 1, 1];
    private static readonly byte[] RealModeKinds = [(byte)FastOp.Nop, (byte)FastOp.MovRegImm8, (byte)FastOp.AluRegReg16, (byte)FastOp.IncReg16, (byte)FastOp.DecReg16];

    [Fact]
    public void TryBuildDecodedBlock_RealModeInstructions_ShouldPreserveDecodedMetadata()
    {
        var cpu = CreateCpu();
        var eipBefore = cpu.GetRegister("EIP");
        byte[] code = [0x90, 0xB0, 0x7F, 0x01, 0xC0, 0x40, 0x48];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];

        var built = cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0x12, 0x34, block, out var metadata);

        Assert.True(built);
        Assert.Equal(5, metadata.InstructionCount);
        Assert.Equal(0x200u, metadata.StartEip);
        Assert.Equal(0x12u, metadata.LinearPage);
        Assert.Equal(0x34u, metadata.PhysicalPage);
        Assert.Equal((byte)1, metadata.ModeTag);
        Assert.Equal(RealModeEips, block[..5].ToArray().Select(static item => item.Eip));
        Assert.Equal(RealModeBytes, block[..5].ToArray().Select(static item => item.Instruction.RawBytes));
        Assert.Equal(RealModeLengths, block[..5].ToArray().Select(static item => item.Instruction.Length));
        Assert.Equal(RealModeKinds, block[..5].ToArray().Select(static item => item.Instruction.ExecKind));
        Assert.Equal(block[..5].ToArray().Sum(static item => item.Instruction.BaseCycles), metadata.TotalBaseCycles);
        Assert.Equal(eipBefore, cpu.GetRegister("EIP"));
    }

    [Fact]
    public void TryBuildDecodedBlock_ProtectedModeWithOperandOverride_ShouldUseExistingDecoder()
    {
        var cpu = CreateCpu();
        byte[] code = [0x66, 0xB8, 0x34, 0x12, 0xB9, 0x78, 0x56, 0x34, 0x12];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];

        var built = cpu.TryBuildDecodedBlock(code, 0, 0x1000, 0xFFFF, 2, 7, 9, block, out var metadata);

        Assert.True(built);
        Assert.Equal(2, metadata.InstructionCount);
        Assert.Equal((byte)FastOp.MovRegImm16, block[0].Instruction.ExecKind);
        Assert.Equal(0x1234u, block[0].Instruction.Imm);
        Assert.Equal((byte)FastOp.MovRegImm32, block[1].Instruction.ExecKind);
        Assert.Equal(0x12345678u, block[1].Instruction.Imm);
    }

    [Theory]
    [InlineData(0x8B, 0x00)] // MOV from memory
    [InlineData(0x67, 0x90)] // address-size override
    [InlineData(0x2E, 0x90)] // segment override
    [InlineData(0xF3, 0x90)] // REP prefix
    public void TryBuildDecodedBlock_UnsupportedInstructionOrPrefix_ShouldStopBeforeIt(byte first, byte second)
    {
        var cpu = CreateCpu();
        byte[] code = [0x90, first, second, 0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];

        var built = cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0, 0, block, out var metadata);

        Assert.True(built);
        Assert.Equal(1, metadata.InstructionCount);
        Assert.Equal(0x200u, block[0].Eip);
        Assert.Equal((byte)FastOp.Nop, block[0].Instruction.ExecKind);
    }

    [Fact]
    public void TryBuildDecodedBlock_UnsupportedFirstInstruction_ShouldReturnFalse()
    {
        var cpu = CreateCpu();
        byte[] code = [0xEB, 0x00];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];

        Assert.False(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0, 0, block, out var metadata));
        Assert.Equal(0, metadata.InstructionCount);
    }

    [Fact]
    public void TryBuildDecodedBlock_CsLimit_ShouldStopAtLastCompleteInstruction()
    {
        var cpu = CreateCpu();
        byte[] code = [0xB0, 0x12, 0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];

        var built = cpu.TryBuildDecodedBlock(code, 0, 0x200, 0x201, 1, 0, 0, block, out var metadata);

        Assert.True(built);
        Assert.Equal(1, metadata.InstructionCount);
        Assert.Equal(2, block[0].Instruction.Length);
    }

    [Fact]
    public void TryBuildDecodedBlock_PageBoundary_ShouldNotReadNextPage()
    {
        var cpu = CreateCpu();
        byte[] twoPages = new byte[8192];
        twoPages[4095] = 0xB8; // Truncated MOV immediate must not consume bytes from the next page.
        twoPages[4096] = 0x90;
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];

        Assert.False(cpu.TryBuildDecodedBlock(twoPages, 4095, 0xFFF, 0xFFFF, 1, 0x10, 0x20, block, out var emptyMetadata));
        Assert.Equal(0, emptyMetadata.InstructionCount);

        twoPages[4095] = 0x90;
        var built = cpu.TryBuildDecodedBlock(twoPages, 4095, 0xFFF, 0xFFFF, 1, 0x10, 0x20, block, out var metadata);

        Assert.True(built);
        Assert.Equal(1, metadata.InstructionCount);
        Assert.Equal(4095, block[0].PageOffset);
    }

    [Fact]
    public void TryBuildDecodedBlock_ShouldStopAtSixteenInstructions()
    {
        var cpu = CreateCpu();
        byte[] code = Enumerable.Repeat((byte)0x90, 20).ToArray();
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[20];

        var built = cpu.TryBuildDecodedBlock(code, 0, 0, 0xFFFF, 1, 0, 0, block, out var metadata);

        Assert.True(built);
        Assert.Equal(16, metadata.InstructionCount);
    }

    private static Cpu80386 CreateCpu() => new(new TestBus(), new NullPorts());

    private sealed class TestBus : IBus
    {
        public byte Read(uint address) => 0;
        public void Write(uint address, byte value) { }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
