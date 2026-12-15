using Embersail.Core.Memory;

namespace Embersail.Tests;

/// <summary>Tests for the canonical memory-map signature.</summary>
public sealed class MappedMemoryBusSignatureTests
{
    [Fact]
    public void Registration_order_does_not_change_the_signature()
    {
        var first = new RamDevice(4, "first");
        var second = new RamDevice(4, "second");
        var forward = new MemoryMapBuilder()
            .Map("first", 0x1000, 4, first)
            .Map("second", 0x2000, 4, second)
            .Build();
        var reversed = new MemoryMapBuilder()
            .Map("second", 0x2000, 4, second)
            .Map("first", 0x1000, 4, first)
            .Build();

        Assert.Equal(forward.Signature, reversed.Signature);
    }

    [Fact]
    public void Policy_and_fill_participate_in_the_signature()
    {
        var baseline = new MemoryMapBuilder().WithUnmappedAccess(UnmappedAccessPolicy.ReturnConstant, 0xFF).Build();
        var otherPolicy = new MemoryMapBuilder().WithUnmappedAccess(UnmappedAccessPolicy.Throw).Build();
        var otherFill = new MemoryMapBuilder().WithUnmappedAccess(UnmappedAccessPolicy.ReturnConstant, 0x00).Build();

        Assert.NotEqual(baseline.Signature, otherPolicy.Signature);
        Assert.NotEqual(baseline.Signature, otherFill.Signature);
    }

    [Fact]
    public void Device_type_and_configuration_participate_in_the_signature()
    {
        var ramOnly = new MemoryMapBuilder().Map("slot", 0x1000, 4, new RamDevice(4)).Build();
        var framebuffer = new MemoryMapBuilder().Map("slot", 0x1000, 4, new Embersail.Core.Video.FramebufferDevice(8, 4)).Build();
        var otherRam = new MemoryMapBuilder().Map("slot", 0x1000, 8, new RamDevice(8)).Build();

        Assert.NotEqual(ramOnly.Signature, framebuffer.Signature);
        Assert.NotEqual(ramOnly.Signature, otherRam.Signature);
    }

    [Fact]
    public void Swapped_devices_of_the_same_type_change_the_signature()
    {
        var first = new RamDevice(4, "ram-a");
        var second = new RamDevice(4, "ram-b");
        var normal = new MemoryMapBuilder()
            .Map("low", 0x1000, 4, first)
            .Map("high", 0x2000, 4, second)
            .Build();
        var swapped = new MemoryMapBuilder()
            .Map("low", 0x1000, 4, second)
            .Map("high", 0x2000, 4, first)
            .Build();

        Assert.NotEqual(normal.Signature, swapped.Signature);
    }

    [Fact]
    public void Signature_is_a_hex_digest()
    {
        var signature = new MemoryMapBuilder().Build().Signature;

        Assert.Equal(64, signature.Length);
        Assert.All(signature, character => Assert.True(char.IsAsciiHexDigitLower(character)));
    }
}
