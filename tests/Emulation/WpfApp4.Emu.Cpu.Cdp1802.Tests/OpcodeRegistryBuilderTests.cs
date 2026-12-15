using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Handlers;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Tests for registry building rules and freeze semantics.</summary>
public sealed class OpcodeRegistryBuilderTests
{
    [Fact]
    public void Empty_registry_has_only_undefined_entries()
    {
        var registry = OpcodeRegistryBuilder.Empty().Finish();

        Assert.Equal(256, registry.Length);
        for (var opcode = 0; opcode <= 0xFF; opcode++)
        {
            Assert.False(registry.IsDefined((byte)opcode));
        }
    }

    [Fact]
    public void Later_registration_wins_over_a_group()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x0, _ => IdlHandler.Handle)
            .Register(0x00, LdiHandler.Handle)
            .Finish();

        Assert.True(registry.IsDefined(0x00));
        Assert.NotEqual(IdlHandler.Handle, registry.HandlerFor(0x00));
    }

    [Fact]
    public void Idl_registered_after_group_zero_is_not_overwritten()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x0, _ => LdiHandler.Handle)
            .Register(0x00, IdlHandler.Handle)
            .Finish();

        Assert.Equal(IdlHandler.Handle, registry.HandlerFor(0x00));
    }

    [Fact]
    public void Range_ending_at_ff_registers_every_entry()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .RegisterRange(0x80, 0xFF, _ => IdlHandler.Handle)
            .Finish();

        Assert.True(registry.IsDefined(0x80));
        Assert.True(registry.IsDefined(0xFF));
        Assert.False(registry.IsDefined(0x7F));
    }

    [Fact]
    public void Remove_restores_the_undefined_sentinel()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .Register(0x10, IdlHandler.Handle)
            .Remove(0x10)
            .Finish();

        Assert.False(registry.IsDefined(0x10));
    }

    [Fact]
    public void Captured_register_bindings_change_the_signature()
    {
        var storeIn1 = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x5, _ => StrHandler.ForRegister(1))
            .Finish();
        var storeIn2 = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x5, _ => StrHandler.ForRegister(2))
            .Finish();

        Assert.NotEqual(storeIn1.Signature, storeIn2.Signature);
    }

    [Fact]
    public void Extension_registry_participates_in_the_signature()
    {
        var withoutExtension = OpcodeRegistryBuilder.Empty().Finish();
        var withExtension = OpcodeRegistryBuilder.Empty()
            .WithExtendedRegistry(extended => extended.Register(0x90, IdlHandler.Handle))
            .Finish();

        Assert.NotEqual(withoutExtension.Signature, withExtension.Signature);
    }

    [Fact]
    public void Remove_group_clears_all_sixteen_entries()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .RegisterGroup(0x3, _ => IdlHandler.Handle)
            .RemoveGroup(0x3)
            .Finish();

        for (var opcode = 0x30; opcode <= 0x3F; opcode++)
        {
            Assert.False(registry.IsDefined((byte)opcode));
        }
    }

    [Fact]
    public void Invalid_arguments_are_rejected()
    {
        var builder = OpcodeRegistryBuilder.Empty();

        Assert.Throws<ArgumentNullException>(() => builder.Register(0x10, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.RegisterGroup(0x10, _ => IdlHandler.Handle));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.RegisterRange(0xFF, 0x00, _ => IdlHandler.Handle));
        Assert.Throws<ArgumentNullException>(() => builder.RegisterGroup(0x1, null!));
    }

    [Fact]
    public void Inherit_copies_entries_without_modifying_the_parent()
    {
        var parent = OpcodeRegistryBuilder.Empty()
            .Register(0x10, IdlHandler.Handle)
            .Finish();

        var child = OpcodeRegistryBuilder.Inherit(parent)
            .Register(0x10, LdiHandler.Handle)
            .Finish();

        Assert.Equal(IdlHandler.Handle, parent.HandlerFor(0x10));
        Assert.Equal(LdiHandler.Handle, child.HandlerFor(0x10));
        Assert.NotEqual(parent.Signature, child.Signature);
    }

    [Fact]
    public void Prefix_must_remain_undefined_when_an_extension_registry_exists()
    {
        var builder = OpcodeRegistryBuilder.Empty()
            .Register(0x68, IdlHandler.Handle)
            .WithExtendedRegistry(extended => extended.Register(0x90, IdlHandler.Handle));

        Assert.Throws<InvalidOperationException>(() => builder.Finish());
    }

    [Fact]
    public void Finished_builder_cannot_be_reused()
    {
        var builder = OpcodeRegistryBuilder.Empty();
        builder.Finish();

        Assert.Throws<InvalidOperationException>(() => builder.Register(0x10, IdlHandler.Handle));
        Assert.Throws<InvalidOperationException>(() => builder.Finish());
    }

    [Fact]
    public void Extended_registry_is_independent_of_the_primary_table()
    {
        var registry = OpcodeRegistryBuilder.Empty()
            .WithExtendedRegistry(extended => extended.Register(0x90, IdlHandler.Handle))
            .Finish();

        Assert.NotNull(registry.Extended);
        Assert.Equal(256, registry.Extended.Length);
        Assert.True(registry.Extended.IsDefined(0x90));
        Assert.False(registry.Extended.IsDefined(0x91));
        Assert.False(registry.IsDefined(0x90));
    }

    [Fact]
    public void Factory_failure_invalidates_the_builder()
    {
        var builder = OpcodeRegistryBuilder.Empty();

        Assert.Throws<InvalidOperationException>(() => builder.RegisterGroup(0x2, n =>
        {
            if (n == 3)
            {
                throw new InvalidOperationException("factory failure");
            }

            return IdlHandler.Handle;
        }));

        Assert.Throws<InvalidOperationException>(() => builder.Register(0x10, IdlHandler.Handle));
    }

    [Fact]
    public void Signature_is_derived_from_the_entries()
    {
        var same_entries = OpcodeRegistryBuilder.Empty().Register(0x10, IdlHandler.Handle).Finish();
        var same_entries_again = OpcodeRegistryBuilder.Empty().Register(0x10, IdlHandler.Handle).Finish();
        var different = OpcodeRegistryBuilder.Empty().Register(0x10, LdiHandler.Handle).Finish();

        Assert.Equal(same_entries.Signature, same_entries_again.Signature);
        Assert.NotEqual(same_entries.Signature, different.Signature);
    }

    [Fact]
    public void Str_factory_rejects_out_of_range_registers()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StrHandler.ForRegister(0x10));
    }
}
