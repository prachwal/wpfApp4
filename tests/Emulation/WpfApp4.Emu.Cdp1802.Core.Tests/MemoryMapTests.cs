using Embersail.Core.Memory;

namespace Embersail.Tests;

/// <summary>Tests for RAM/ROM devices and the mapped memory bus.</summary>
public sealed class MemoryMapTests
{
    [Fact]
    public void Rom_reads_firmware_bytes()
    {
        var rom = new RomDevice(new byte[] { 0xF8, 0x42 });

        Assert.Equal(2, rom.Size);
        Assert.Equal((byte)0xF8, rom.Read(0));
        Assert.Equal((byte)0x42, rom.Read(1));
    }

    [Fact]
    public void Rom_write_is_ignored_by_default()
    {
        var rom = new RomDevice(new byte[] { 0x11 });

        rom.Write(0, 0x22);

        Assert.Equal((byte)0x11, rom.Read(0));
    }

    [Fact]
    public void Rom_write_throws_in_diagnostic_mode()
    {
        var rom = new RomDevice(new byte[] { 0x11 }, RomWritePolicy.Throw);

        Assert.Throws<InvalidOperationException>(() => rom.Write(0, 0x22));
    }

    [Fact]
    public void Mapped_bus_routes_to_devices_and_uses_offsets()
    {
        var ram = new RamDevice(0x100);
        var bus = new MemoryMapBuilder()
            .Map("ram", 0x2000, 0x100, ram)
            .Build();

        bus.Write(0x2003, 0x7E);

        Assert.Equal((byte)0x7E, ram.Read(3));
        Assert.Equal((byte)0x7E, bus.Read(0x2003));
    }

    [Fact]
    public void Device_offset_selects_the_exposed_window()
    {
        var ram = new RamDevice(new byte[] { 0x00, 0x11, 0x22, 0x33 });
        var bus = new MemoryMapBuilder()
            .Map("window", 0x2000, 2, ram, deviceOffset: 2)
            .Build();

        Assert.Equal((byte)0x22, bus.Read(0x2000));
        Assert.Equal((byte)0x33, bus.Read(0x2001));
    }

    [Fact]
    public void Failed_map_leaves_the_builder_usable()
    {
        var builder = new MemoryMapBuilder()
            .Map("first", 0x1000, 0x10, new RamDevice(0x10));

        Assert.Throws<ArgumentException>(() => builder.Map("first", 0x2000, 0x10, new RamDevice(0x10)));
        builder.Map("second", 0x2000, 0x10, new RamDevice(0x10));
        var bus = builder.Build();

        Assert.Equal(2, bus.Regions.Length);
    }

    [Fact]
    public void Ram_constructor_copies_initial_contents()
    {
        var initial = new byte[] { 0x01, 0x02 };
        var ram = new RamDevice(initial);

        initial[0] = 0xFF;

        Assert.Equal((byte)0x01, ram.Read(0));
    }

    [Fact]
    public void Rom_rejects_empty_and_oversized_images()
    {
        Assert.Throws<ArgumentException>(() => new RomDevice(ReadOnlySpan<byte>.Empty));
        Assert.Throws<ArgumentException>(() => new RomDevice(new byte[65537]));
    }

    [Fact]
    public void Aliased_device_shares_state()
    {
        var ram = new RamDevice(1);
        var bus = new MemoryMapBuilder()
            .Map("low", 0x1000, 1, ram)
            .Map("high", 0x9000, 1, ram)
            .Build();

        bus.Write(0x1000, 0x33);

        Assert.Equal((byte)0x33, bus.Read(0x9000));
    }

    [Fact]
    public void Unmapped_address_returns_configured_constant()
    {
        var bus = new MemoryMapBuilder()
            .Map("ram", 0x0000, 0x10, new RamDevice(0x10))
            .WithUnmappedAccess(UnmappedAccessPolicy.ReturnConstant, 0xAA)
            .Build();

        bus.Write(0xF000, 0x01);

        Assert.Equal((byte)0xAA, bus.Read(0xF000));
    }

    [Fact]
    public void Overlapping_regions_are_rejected()
    {
        var builder = new MemoryMapBuilder()
            .Map("first", 0x1000, 0x100, new RamDevice(0x100));

        Assert.Throws<ArgumentException>(() => builder.Map("second", 0x1080, 0x100, new RamDevice(0x100)));
    }

    [Fact]
    public void Region_must_fit_inside_device()
    {
        var builder = new MemoryMapBuilder();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => builder.Map("ram", 0x0000, 0x200, new RamDevice(0x100)));
    }

    [Fact]
    public void Full_64k_region_is_supported()
    {
        var bus = new MemoryMapBuilder()
            .Map("all", 0x0000, 65536, new RamDevice(65536))
            .Build();

        bus.Write(0xFFFF, 0x5A);

        Assert.Equal((byte)0x5A, bus.Read(0xFFFF));
    }

    [Fact]
    public void Builder_cannot_be_reused_after_build()
    {
        var builder = new MemoryMapBuilder().Map("ram", 0, 0x10, new RamDevice(0x10));
        builder.Build();

        Assert.Throws<InvalidOperationException>(() => builder.Map("more", 0x20, 0x10, new RamDevice(0x10)));
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void Throw_policy_reports_unmapped_access()
    {
        var bus = new MemoryMapBuilder()
            .WithUnmappedAccess(UnmappedAccessPolicy.Throw)
            .Build();

        Assert.Throws<InvalidOperationException>(() => bus.Read(0x1234));
        Assert.Throws<InvalidOperationException>(() => bus.Write(0x1234, 0x00));
    }
}
