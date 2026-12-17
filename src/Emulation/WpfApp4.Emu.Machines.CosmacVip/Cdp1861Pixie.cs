using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.CosmacVip;

public sealed record Cdp1861PixieSnapshot(
    bool DisplayEnabled,
    bool Ef1Active,
    int CurrentScanline,
    byte[] DmaBuffer,
    uint[] Framebuffer);

/// <summary>
/// RCA CDP1861 Pixie Video Display Controller emulation.
/// Provides 64x32 monochrome framebuffer, IN 1 / OUT 1 display enable/disable,
/// EF1 sense line active during display/frame sync, and DMA-OUT requests.
/// </summary>
public sealed class Cdp1861Pixie : IDevice
{
    public const int StandardWidth = 64;
    public const int StandardHeight = 32;
    public const int FramePixels = StandardWidth * StandardHeight;

    private readonly uint[] _framebuffer = new uint[FramePixels];
    private readonly byte[] _dmaBuffer = new byte[8];
    private bool _displayEnabled;
    private bool _ef1Active;
    private int _currentScanline;
    private long _frameVersion;

    public string Name => "CDP1861 Pixie";
    public int Width { get; } = StandardWidth;
    public int Height { get; } = StandardHeight;
    public ReadOnlySpan<uint> Framebuffer => _framebuffer;
    public bool DisplayEnabled => _displayEnabled;
    public bool Ef1Active => _ef1Active;
    public long FrameVersion => _frameVersion;

    public event Action? FrameCompleted;

    public byte Read(ushort port)
    {
        // IN 1 enables display and resets timing
        _displayEnabled = true;
        _ef1Active = true;
        _currentScanline = 0;
        return 0xFF;
    }

    public void Write(ushort port, byte value)
    {
        // OUT 1 disables display
        _displayEnabled = false;
        _ef1Active = false;
        _currentScanline = 0;
    }

    public void Advance(long cycles)
    {
    }

    /// <summary>
    /// Feeds 8 bytes of video data for the current scanline via DMA-OUT.
    /// In 64x32 mode, each pixel row is rendered across 4 scanlines.
    /// </summary>
    public void FeedDmaScanline(ReadOnlySpan<byte> scanlineBytes)
    {
        if (!_displayEnabled)
        {
            return;
        }

        if (scanlineBytes.Length >= 8)
        {
            scanlineBytes[..8].CopyTo(_dmaBuffer);
        }
        else
        {
            scanlineBytes.CopyTo(_dmaBuffer);
            for (int i = scanlineBytes.Length; i < 8; i++)
            {
                _dmaBuffer[i] = 0;
            }
        }

        int pixelRow = _currentScanline / 4;
        if (pixelRow is >= 0 and < StandardHeight)
        {
            // Each of the 8 bytes contains 8 pixels (MSB first)
            for (int byteIdx = 0; byteIdx < 8; byteIdx++)
            {
                byte b = _dmaBuffer[byteIdx];
                for (int bit = 0; bit < 8; bit++)
                {
                    int x = (byteIdx * 8) + (7 - bit);
                    if (x < StandardWidth)
                    {
                        bool pixelOn = (b & (1 << bit)) != 0;
                        _framebuffer[(pixelRow * StandardWidth) + x] = pixelOn ? 0xFFFFFFFF : 0xFF000000;
                    }
                }
            }
        }

        _currentScanline++;
        if (_currentScanline >= StandardHeight * 4)
        {
            _currentScanline = 0;
            _ef1Active = false;
            _frameVersion++;
            FrameCompleted?.Invoke();
        }
        else
        {
            _ef1Active = true;
        }
    }

    public long CopyFrameTo(Span<uint> bgra)
    {
        if (bgra.Length != FramePixels)
        {
            throw new ArgumentException($"COSMAC VIP frame must be {StandardWidth}x{StandardHeight} pixels.", nameof(bgra));
        }

        _framebuffer.CopyTo(bgra);
        return _frameVersion;
    }

    public void Reset()
    {
        _displayEnabled = false;
        _ef1Active = false;
        _currentScanline = 0;
        Array.Clear(_dmaBuffer);
        Array.Fill(_framebuffer, 0xFF000000);
        _frameVersion++;
    }

    public Cdp1861PixieSnapshot CaptureState() =>
        new(_displayEnabled, _ef1Active, _currentScanline, (byte[])_dmaBuffer.Clone(), (uint[])_framebuffer.Clone());

    public void RestoreState(Cdp1861PixieSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.DmaBuffer is not { Length: 8 } || snapshot.Framebuffer is not { Length: FramePixels })
        {
            throw new ArgumentException("Invalid CDP1861 Pixie snapshot.", nameof(snapshot));
        }

        _displayEnabled = snapshot.DisplayEnabled;
        _ef1Active = snapshot.Ef1Active;
        _currentScanline = snapshot.CurrentScanline;
        snapshot.DmaBuffer.CopyTo(_dmaBuffer, 0);
        snapshot.Framebuffer.CopyTo(_framebuffer, 0);
        _frameVersion++;
    }
}
