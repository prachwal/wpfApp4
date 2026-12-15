using Embersail.Core.Snapshots;
using Embersail.Core.Video;

namespace Embersail.Tests;

/// <summary>Tests for the framebuffer device and its dirty-region capture.</summary>
public sealed class FramebufferTests
{
    [Fact]
    public void Write_updates_pixels_and_first_capture_covers_screen()
    {
        var framebuffer = new FramebufferDevice(8, 2);
        framebuffer.Write(0, 0b10000001);

        var captured = framebuffer.TryCaptureFrame(out var update);

        Assert.True(captured);
        Assert.NotNull(update);
        Assert.Equal(new DirtyRegion(0, 0, 8, 2), update.DirtyRegions.Span[0]);
        Assert.Equal((byte)0b10000001, update.Pixels.Span[0]);
    }

    [Fact]
    public void Second_capture_without_changes_returns_false()
    {
        var framebuffer = new FramebufferDevice(8, 2);
        framebuffer.TryCaptureFrame(out _);

        var captured = framebuffer.TryCaptureFrame(out var update);

        Assert.False(captured);
        Assert.Null(update);
    }

    [Fact]
    public void Identical_write_does_not_mark_dirty_or_change_version()
    {
        var framebuffer = new FramebufferDevice(8, 1);
        framebuffer.Write(0, 0x0F);
        framebuffer.TryCaptureFrame(out _);
        var version = framebuffer.Version;

        framebuffer.Write(0, 0x0F);
        var captured = framebuffer.TryCaptureFrame(out _);

        Assert.False(captured);
        Assert.Equal(version, framebuffer.Version);
    }

    [Fact]
    public void Changed_rows_are_merged_into_regions()
    {
        var framebuffer = new FramebufferDevice(16, 4);
        framebuffer.TryCaptureFrame(out _);
        framebuffer.Write(2, 0x01);
        framebuffer.Write(4, 0x01);

        framebuffer.TryCaptureFrame(out var update);

        Assert.NotNull(update);
        Assert.Single(update.DirtyRegions.ToArray());
        Assert.Equal(new DirtyRegion(0, 1, 16, 2), update.DirtyRegions.Span[0]);
    }

    [Fact]
    public void Disjoint_rows_form_separate_ordered_regions()
    {
        var framebuffer = new FramebufferDevice(8, 4);
        framebuffer.TryCaptureFrame(out _);
        framebuffer.Write(3, 0x01);
        framebuffer.Write(0, 0x01);

        framebuffer.TryCaptureFrame(out var update);

        Assert.NotNull(update);
        var regions = update.DirtyRegions.ToArray();
        Assert.Equal(2, regions.Length);
        Assert.Equal(new DirtyRegion(0, 0, 8, 1), regions[0]);
        Assert.Equal(new DirtyRegion(0, 3, 8, 1), regions[1]);
    }

    [Fact]
    public void Restore_rejects_a_different_geometry_with_the_same_size()
    {
        var eightByTwo = new FramebufferDevice(8, 2);
        var state = eightByTwo.CaptureDeviceState();
        var sixteenByOne = new FramebufferDevice(16, 1);

        Assert.Throws<ArgumentException>(() => sixteenByOne.RestoreDeviceState(state));
    }

    [Fact]
    public void Captured_frame_is_not_affected_by_later_writes()
    {
        var framebuffer = new FramebufferDevice(8, 1);
        framebuffer.Write(0, 0x01);
        framebuffer.TryCaptureFrame(out var update);
        framebuffer.Write(0, 0xFF);

        Assert.NotNull(update);
        Assert.Equal((byte)0x01, update.Pixels.Span[0]);
    }

    [Fact]
    public void Restore_marks_whole_screen_dirty_and_bumps_epoch()
    {
        var framebuffer = new FramebufferDevice(8, 1);
        framebuffer.Write(0, 0x80);
        var state = framebuffer.CaptureDeviceState();
        framebuffer.Clear();
        framebuffer.TryCaptureFrame(out _);
        var epoch = framebuffer.Epoch;

        framebuffer.RestoreDeviceState(state);

        Assert.True(framebuffer.TryCaptureFrame(out var update));
        Assert.NotNull(update);
        Assert.Equal(epoch + 1, update.Epoch);
        Assert.Equal((byte)0x80, update.Pixels.Span[0]);
    }

    [Fact]
    public void Restore_rejects_other_device_state()
    {
        var framebuffer = new FramebufferDevice(8, 1);
        var foreign = new DeviceState("other", "8x1", new byte[1]);

        Assert.Throws<ArgumentException>(() => framebuffer.RestoreDeviceState(foreign));
    }

    [Fact]
    public void Bitmap_helpers_use_msb_first_layout()
    {
        Assert.Equal(1, MonochromeBitmap.Stride(8));
        Assert.Equal(4, MonochromeBitmap.Size(16, 2));
        Assert.Equal(1, MonochromeBitmap.Offset(8, 3, 1));
        Assert.Equal((byte)0x20, MonochromeBitmap.Mask(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => MonochromeBitmap.Validate(7, 1));
    }
}
