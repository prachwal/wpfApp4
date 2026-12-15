using Embersail.Core.Memory;
using Embersail.Core.Snapshots;

namespace Embersail.Core.Video;

/// <summary>Memory-mapped monochrome framebuffer with row-granular dirty tracking.</summary>
public sealed class FramebufferDevice : IMemoryDevice, IMemoryInspectable, IFrameSource, IStatefulDevice
{
    private readonly byte[] pixels;
    private readonly bool[] dirtyRows;
    private long version;
    private long epoch = 1;

    /// <summary>Initializes a new instance of the <see cref="FramebufferDevice"/> class.</summary>
    /// <param name="width">The frame width in pixels; a positive multiple of 8.</param>
    /// <param name="height">The frame height in pixels.</param>
    public FramebufferDevice(int width, int height)
    {
        MonochromeBitmap.Validate(width, height);
        Width = width;
        Height = height;
        pixels = new byte[MonochromeBitmap.Size(width, height)];
        dirtyRows = new bool[height];
        Array.Fill(dirtyRows, true);
    }

    /// <summary>Gets the stable device identifier.</summary>
    public string DeviceId => "framebuffer";

    /// <summary>Gets the frame width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the frame height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the current image version within the presentation epoch.</summary>
    public long Version => version;

    /// <summary>Gets the current presentation epoch.</summary>
    public long Epoch => epoch;

    /// <summary>Gets the number of pixel bytes.</summary>
    public int Size => pixels.Length;

    /// <summary>Gets the device configuration signature used to validate restores.</summary>
    public string Configuration => $"{Width}x{Height}";

    /// <inheritdoc />
    public byte Read(int offset)
    {
        ValidateOffset(offset);
        return pixels[offset];
    }

    /// <inheritdoc />
    public void Write(int offset, byte value)
    {
        ValidateOffset(offset);
        if (pixels[offset] == value)
        {
            return;
        }

        if (version == long.MaxValue)
        {
            throw new InvalidOperationException("Frame version would overflow.");
        }

        pixels[offset] = value;
        version++;
        dirtyRows[offset / MonochromeBitmap.Stride(Width)] = true;
    }

    /// <inheritdoc />
    public bool TryPeek(int offset, out byte value)
    {
        if (offset < 0 || offset >= pixels.Length)
        {
            value = 0;
            return false;
        }

        value = pixels[offset];
        return true;
    }

    /// <inheritdoc />
    public bool TryCaptureFrame(out FrameUpdate? update)
    {
        var firstDirtyRow = Array.IndexOf(dirtyRows, true);
        if (firstDirtyRow < 0)
        {
            update = null;
            return false;
        }

        var regions = CollectDirtyRegions(firstDirtyRow);
        update = new FrameUpdate(epoch, version, Width, Height, PixelFormat.MonochromeMsbFirst, regions, pixels);
        Array.Fill(dirtyRows, false);
        return true;
    }

    /// <inheritdoc />
    public DeviceState CaptureDeviceState() => new(DeviceId, Configuration, pixels);

    /// <inheritdoc />
    public void ValidateRestore(DeviceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!string.Equals(state.DeviceId, DeviceId, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Expected device state for '{DeviceId}'.", nameof(state));
        }

        if (!string.Equals(state.Configuration, Configuration, StringComparison.Ordinal))
        {
            throw new ArgumentException("Device state geometry does not match the framebuffer.", nameof(state));
        }

        if (state.Payload.Length != pixels.Length)
        {
            throw new ArgumentException("Device state size does not match the framebuffer.", nameof(state));
        }
    }

    /// <inheritdoc />
    public void RestoreDeviceState(DeviceState state)
    {
        ValidateRestore(state);
        if (version == long.MaxValue || epoch == long.MaxValue)
        {
            throw new InvalidOperationException("Frame version or epoch would overflow.");
        }

        state.Payload.Span.CopyTo(pixels);
        version++;
        epoch++;
        Array.Fill(dirtyRows, true);
    }

    /// <summary>Clears the screen and marks it fully dirty.</summary>
    public void Clear()
    {
        if (version == long.MaxValue)
        {
            throw new InvalidOperationException("Frame version would overflow.");
        }

        Array.Clear(pixels);
        version++;
        Array.Fill(dirtyRows, true);
    }

    private List<DirtyRegion> CollectDirtyRegions(int firstDirtyRow)
    {
        var regions = new List<DirtyRegion>();
        var row = firstDirtyRow;
        while (row < Height)
        {
            if (!dirtyRows[row])
            {
                row++;
                continue;
            }

            var start = row;
            while (row < Height && dirtyRows[row])
            {
                row++;
            }

            regions.Add(new DirtyRegion(0, start, Width, row - start));
        }

        return regions;
    }

    private void ValidateOffset(int offset)
    {
        if (offset < 0 || offset >= pixels.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Offset is outside the framebuffer.");
        }
    }
}
