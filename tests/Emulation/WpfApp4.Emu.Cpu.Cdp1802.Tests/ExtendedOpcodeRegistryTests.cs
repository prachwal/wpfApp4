using WpfApp4.Emu.Cpu.Cdp1802;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Coverage of the frozen 68 extension registry.</summary>
public sealed class ExtendedOpcodeRegistryTests
{
    [Fact]
    public void Registry_has_256_entries_and_resolves_the_expected_positions()
    {
        var registry = Cdp1804ExtendedRegistry.Create();

        Assert.Equal(256, registry.Length);
        Assert.Equal(137, Enumerable.Range(0, 256).Count(opcode => registry.IsDefined((byte)opcode)));
        Assert.True(registry.IsDefined(0x00));
        Assert.True(registry.IsDefined(0x0D));
        Assert.True(registry.IsDefined(0x20));
        Assert.True(registry.IsDefined(0x2F));
        Assert.True(registry.IsDefined(0x3E));
        Assert.True(registry.IsDefined(0x3F));
        Assert.True(registry.IsDefined(0x60));
        Assert.True(registry.IsDefined(0x6F));
        Assert.True(registry.IsDefined(0x74));
        Assert.True(registry.IsDefined(0x76));
        Assert.True(registry.IsDefined(0x77));
        Assert.True(registry.IsDefined(0x7C));
        Assert.True(registry.IsDefined(0x7F));
        Assert.True(registry.IsDefined(0x80));
        Assert.True(registry.IsDefined(0x8F));
        Assert.True(registry.IsDefined(0x90));
        Assert.True(registry.IsDefined(0x9F));
        Assert.True(registry.IsDefined(0xA0));
        Assert.True(registry.IsDefined(0xAF));
        Assert.True(registry.IsDefined(0xB0));
        Assert.True(registry.IsDefined(0xBF));
        Assert.True(registry.IsDefined(0xC0));
        Assert.True(registry.IsDefined(0xCF));
        Assert.True(registry.IsDefined(0xF4));
        Assert.True(registry.IsDefined(0xF7));
        Assert.True(registry.IsDefined(0xFC));
        Assert.True(registry.IsDefined(0xFF));
    }

    [Theory]
    [InlineData(0x0E)]
    [InlineData(0x0F)]
    [InlineData(0x10)]
    [InlineData(0x1F)]
    [InlineData(0x30)]
    [InlineData(0x3D)]
    [InlineData(0x40)]
    [InlineData(0x50)]
    [InlineData(0x70)]
    [InlineData(0x71)]
    [InlineData(0x72)]
    [InlineData(0x73)]
    [InlineData(0x75)]
    [InlineData(0x78)]
    [InlineData(0x79)]
    [InlineData(0x7A)]
    [InlineData(0x7B)]
    [InlineData(0x7D)]
    [InlineData(0x7E)]
    [InlineData(0xD0)]
    [InlineData(0xD5)]
    [InlineData(0xDF)]
    [InlineData(0xE0)]
    [InlineData(0xF0)]
    [InlineData(0xF1)]
    [InlineData(0xF3)]
    [InlineData(0xF5)]
    [InlineData(0xF6)]
    [InlineData(0xF8)]
    [InlineData(0xF9)]
    [InlineData(0xFB)]
    [InlineData(0xFD)]
    [InlineData(0xFE)]
    public void Undefined_positions_keep_the_sentinel(byte opcode)
    {
        var registry = Cdp1804ExtendedRegistry.Create();

        Assert.False(registry.IsDefined(opcode));
        Assert.Same(UndefinedHandler.Instance, registry.HandlerFor(opcode));
    }

    [Fact]
    public void Full_registry_inherits_the_primary_table_and_adds_the_prefix()
    {
        var full = Cdp1804ExtendedRegistry.CreateFull();

        Assert.True(full.IsDefined(0xF8));
        Assert.False(full.IsDefined(0x68));
        Assert.NotNull(full.Extended);
        Assert.True(full.Extended.IsDefined(0x8F));
        Assert.Equal(256, full.Extended.Length);
    }

    [Fact]
    public void Signature_is_stable_across_instances()
    {
        Assert.Equal(Cdp1804ExtendedRegistry.Create().Signature, Cdp1804ExtendedRegistry.Create().Signature);
        Assert.Equal(Cdp1804ExtendedRegistry.CreateFull().Signature, Cdp1804ExtendedRegistry.CreateFull().Signature);
    }
}
