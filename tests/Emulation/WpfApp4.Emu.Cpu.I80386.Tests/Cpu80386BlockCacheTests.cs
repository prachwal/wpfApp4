using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386BlockCacheTests
{
    [Theory]
    [InlineData(Cpu80386Model.I80386DX)]
    [InlineData(Cpu80386Model.I80486DX2)]
    public void TryGet_AfterStore_ShouldReturnSameDecodedBlock(Cpu80386Model model)
    {
        var cpu = CreateCpu(model);
        byte[] code = [0x90, 0xB0, 0x42, 0x90];
        Span<DecodedBlockInstruction> builtBlock = stackalloc DecodedBlockInstruction[16];
        Span<DecodedBlockInstruction> cachedBlock = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0x10, 0x20000, builtBlock, out var metadata));

        var cache = new DecodedBlockCache();
        var key = Key(0x10, 0x20000);
        Assert.True(cache.TryStore(key, metadata, code, builtBlock[..metadata.InstructionCount]));
        Assert.True(cache.TryGet(key, code, cachedBlock, out var cachedMetadata));

        Assert.Equal(metadata, cachedMetadata);
        Assert.Equal(builtBlock[..metadata.InstructionCount].ToArray(), cachedBlock[..metadata.InstructionCount].ToArray());
        Assert.Equal(1, cache.Hits);
        Assert.Equal(0, cache.Misses);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void TryGet_ChangedMappingOrModeContext_ShouldMiss(int contextField)
    {
        var cpu = CreateCpu(Cpu80386Model.I80386DX);
        byte[] code = [0x90, 0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0x10, 0x20000, block, out var metadata));
        var cache = new DecodedBlockCache();
        var key = Key(0x10, 0x20000);
        Assert.True(cache.TryStore(key, metadata, code, block[..metadata.InstructionCount]));
        var changed = contextField switch
        {
            0 => key with { StartEip = key.StartEip + 1 },
            1 => key with { LinearPage = key.LinearPage + 1 },
            2 => key with { PhysicalPage = key.PhysicalPage + 1 },
            3 => key with { CsBase = key.CsBase + 1 },
            4 => key with { CsLimit = key.CsLimit - 1 },
            5 => key with { ModeTag = 2 },
            6 => key with { DefaultOperand32 = true },
            7 => key with { DefaultAddress32 = true },
            8 => key with { PagingEnabled = true, User = true },
            _ => key with { A20Enabled = false }
        };

        Assert.False(cache.TryGet(changed, code, block, out _));
        Assert.Equal(1, cache.Misses);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TryGet_ChangedAnyBlockByte_ShouldRejectStaleBlock(int byteIndex)
    {
        var cpu = CreateCpu(Cpu80386Model.I80386DX);
        byte[] code = [0xB0, 0x42, 0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0x10, 0x20000, block, out var metadata));
        var cache = new DecodedBlockCache();
        var key = Key(0x10, 0x20000);
        Assert.True(cache.TryStore(key, metadata, code, block[..metadata.InstructionCount]));

        code[byteIndex] ^= 0xFF;
        Assert.False(cache.TryGet(key, code, block, out _));
        Assert.Equal(1, cache.ByteMismatches);
        Assert.Equal(1, cache.Misses);
    }

    [Fact]
    public void TryGet_AliasPhysicalPageWrite_ShouldRejectStaleCode()
    {
        var cpu = CreateCpu(Cpu80386Model.I80486DX2);
        byte[] physicalPage = [0xB0, 0x42, 0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(physicalPage, 0, 0x200, 0xFFFF, 1, 0x10, 0x20000, block, out var metadata));
        var cache = new DecodedBlockCache();
        var key = Key(0x10, 0x20000);
        Assert.True(cache.TryStore(key, metadata, physicalPage, block[..metadata.InstructionCount]));

        // A write through another linear alias changes the same physical code page.
        physicalPage[1] = 0x7F;
        Assert.False(cache.TryGet(key, physicalPage, block, out _));
        Assert.Equal(1, cache.ByteMismatches);
    }

    [Fact]
    public void TryGet_AfterResetOrRestore_ShouldUseCurrentCodeBytes()
    {
        var cpu = CreateCpu(Cpu80386Model.I80486DX2);
        byte[] code = [0xB0, 0x42, 0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0x10, 0x20000, block, out var metadata));
        var snapshot = cpu.Capture();
        var cache = new DecodedBlockCache();
        var key = Key(0x10, 0x20000);
        Assert.True(cache.TryStore(key, metadata, code, block[..metadata.InstructionCount]));

        cpu.Reset();
        Assert.True(cache.TryGet(key, code, block, out _));
        cpu.Restore(snapshot);
        code[1] = 0x7F;

        Assert.False(cache.TryGet(key, code, block, out _));
        Assert.Equal(1, cache.ByteMismatches);
    }

    [Fact]
    public void TryGet_Collision_ShouldEvictDeterministically()
    {
        var cpu = CreateCpu(Cpu80386Model.I80386DX);
        byte[] code = [0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0, 0x1000, block, out var metadata));
        var cache = new DecodedBlockCache();
        var first = Key(0, 0x1000);
        var colliding = Key(64, 0x41000);
        Assert.True(cache.TryStore(first, metadata, code, block[..metadata.InstructionCount]));

        Assert.False(cache.TryGet(colliding, code, block, out _));
        Assert.Equal(1, cache.Collisions);
        Assert.True(cache.TryStore(colliding, metadata with { LinearPage = colliding.LinearPage, PhysicalPage = colliding.PhysicalPage }, code, block[..metadata.InstructionCount]));
        Assert.False(cache.TryGet(first, code, block, out _));
        Assert.True(cache.TryGet(colliding, code, block, out _));
        Assert.Equal(2, cache.Collisions);
        Assert.Equal(1, cache.Evictions);
    }

    [Fact]
    public void TryStore_BlockThatExceedsMappedPage_ShouldBeRejected()
    {
        var cpu = CreateCpu(Cpu80386Model.I80386DX);
        byte[] code = [0x90];
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(code, 0, 0x200, 0xFFFF, 1, 0, 0x1000, block, out var metadata));
        var cache = new DecodedBlockCache();
        var invalidBlock = new DecodedBlockInstruction(metadata.StartEip, 1, block[0].Instruction);

        Assert.False(cache.TryStore(Key(0, 0x1000), metadata, code, [invalidBlock]));
    }

    private static DecodedBlockCacheKey Key(uint linearPage, uint physicalPage) => new(
        linearPage, physicalPage, 0x200, 0, 0xFFFF, 1, false, false, false, false, true);

    private static Cpu80386 CreateCpu(Cpu80386Model model) => new(new TestBus(), new NullPorts(), model);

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
