namespace WpfApp4.RasterDisplay;

/// <summary>
/// High-performance, lock-free raster display surface contract intended for emulator cores
/// and real-time framebuffer producers.
/// </summary>
public interface IRasterDisplaySurface
{
    /// <summary>
    /// Current display configuration (resolution, PAR, crop, rotation, scaling, filter).
    /// </summary>
    RasterDisplayConfig Config { get; }

    /// <summary>
    /// Live performance telemetry snapshot.
    /// </summary>
    RasterDisplayMetrics Metrics { get; }

    /// <summary>
    /// Monotonically increasing frame counter incremented on each committed frame.
    /// </summary>
    long FrameVersion { get; }

    /// <summary>
    /// Raised when <see cref="Configure"/> updates the active configuration.
    /// </summary>
    event EventHandler<RasterDisplayConfig>? ConfigChanged;

    /// <summary>
    /// Updates the display configuration. Reallocates triple buffers only when resolution changes.
    /// </summary>
    void Configure(RasterDisplayConfig config);

    /// <summary>
    /// Updates the 256-entry BGRA32 lookup table used by <see cref="SubmitFrameIndexed8"/>.
    /// </summary>
    void SetPalette(ReadOnlySpan<uint> bgra32Palette);

    /// <summary>
    /// Acquires the current producer back buffer for direct zero-copy BGRA32 rendering.
    /// Call <see cref="CommitWriteBuffer"/> once the frame is complete.
    /// </summary>
    Span<uint> AcquireWriteBuffer();

    /// <summary>
    /// Atomically publishes the buffer obtained from <see cref="AcquireWriteBuffer"/> to the display mailbox.
    /// </summary>
    void CommitWriteBuffer();

    /// <summary>
    /// Submits a contiguous BGRA32 framebuffer and publishes it atomically.
    /// </summary>
    void SubmitFrameBgra32(ReadOnlySpan<uint> pixels);

    /// <summary>
    /// Submits a strided BGRA32 framebuffer (in bytes) and publishes it atomically.
    /// </summary>
    void SubmitFrameBgra32(ReadOnlySpan<byte> bytes, int sourceStrideBytes);

    /// <summary>
    /// Submits an 8-bit palette-indexed framebuffer, expanding via the active LUT into BGRA32 and publishing atomically.
    /// </summary>
    void SubmitFrameIndexed8(ReadOnlySpan<byte> indices, int sourceStrideBytes);

    /// <summary>
    /// Submits a 16-bit RGB565 framebuffer, expanding via SIMD/unsafe into BGRA32 and publishing atomically.
    /// </summary>
    void SubmitFrameRgb565(ReadOnlySpan<ushort> pixels, int sourceStridePixels);

    /// <summary>
    /// Copies the latest available BGRA32 framebuffer into <paramref name="destination"/> for diagnostics or screenshot capture.
    /// Returns false if <paramref name="destination"/> is smaller than <c>config.Width * config.Height</c>.
    /// </summary>
    bool TryCopyCurrentFrameBgra32(Span<uint> destination, out RasterDisplayConfig config);

    /// <summary>
    /// Resets accumulated performance counters.
    /// </summary>
    void ResetMetrics();
}
