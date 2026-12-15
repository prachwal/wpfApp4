using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Handlers;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Inheritance and prefix-override rules for primary and extension registries.</summary>
public sealed class RegistryInheritanceTests
{
    [Fact]
    public void Inheriting_the_primary_registry_does_not_change_the_parent()
    {
        var parent = Cdp1804ExtendedRegistry.CreateFull();
        var child = OpcodeRegistryBuilder.Inherit(parent)
            .Register(0xF8, IdlHandler.Handle)
            .Finish();

        Assert.Equal(IdlHandler.Handle, child.HandlerFor(0xF8));
        Assert.NotEqual(IdlHandler.Handle, parent.HandlerFor(0xF8));
    }

    [Fact]
    public void Prefix_override_preserves_unrelated_extension_entries()
    {
        var parent = Cdp1804ExtendedRegistry.CreateFull();
        var child = OpcodeRegistryBuilder.Inherit(parent)
            .WithExtendedRegistry(extended => extended.Register(0x90, ExtendedRegisterHandlers.Rnx))
            .Finish();

        Assert.NotNull(parent.Extended);
        Assert.NotNull(child.Extended);
        Assert.Equal(ExtendedSubroutineHandlers.Sret, parent.Extended.HandlerFor(0x90));
        Assert.Equal(ExtendedRegisterHandlers.Rnx, child.Extended.HandlerFor(0x90));
        Assert.Equal(parent.Extended.HandlerFor(0x91), child.Extended.HandlerFor(0x91));
        Assert.Equal(parent.Extended.HandlerFor(0x8F), child.Extended.HandlerFor(0x8F));
    }

    [Fact]
    public void Extension_builder_inherit_copies_entries_and_leaves_the_parent_frozen()
    {
        var parent = Cdp1804ExtendedRegistry.Create();
        var child = ExtendedOpcodeRegistryBuilder.Inherit(parent)
            .Register(0x00, ExtendedRegisterHandlers.Rnx)
            .Finish();

        Assert.Equal(ExtendedCounterHandlers.Stpc, parent.HandlerFor(0x00));
        Assert.Equal(ExtendedRegisterHandlers.Rnx, child.HandlerFor(0x00));
        Assert.Equal(parent.HandlerFor(0x8F), child.HandlerFor(0x8F));
    }

    [Fact]
    public void Adding_an_extension_to_a_primary_registry_preserves_the_primary_entries()
    {
        var registry = OpcodeRegistryBuilder.Inherit(Minimal1802Registry.Create())
            .UseExtendedRegistry(Cdp1804ExtendedRegistry.Create())
            .Finish();

        Assert.True(registry.IsDefined(0xF8));
        Assert.NotNull(registry.Extended);
        Assert.Equal(Minimal1802Registry.Create().HandlerFor(0xF8), registry.HandlerFor(0xF8));
    }
}
