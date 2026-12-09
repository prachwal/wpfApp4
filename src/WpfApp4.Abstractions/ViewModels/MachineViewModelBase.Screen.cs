using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>The picture of a machine: blending, phosphor filter, the bitmap on screen and the frame for screenshots.</summary>
public abstract partial class MachineViewModelBase
{
    private readonly FrameBlender _frameBlender = new();
    private uint[] _publishedFrame = [];
    private uint[] _presentFrame = [];
    private WriteableBitmap? _screenBitmap;
    private long _presentedVersion = -1;
    private bool _initializingDisplay;

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; }

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; }

    /// <summary>CRT colour effect intensity; 0 is off (see <see cref="CrtColorFilter"/>).</summary>
    [ObservableProperty]
    public partial int CrtStrength { get; set; }

    [ObservableProperty]
    public partial int ColorBleed { get; set; }

    [ObservableProperty]
    public partial int Saturation { get; set; } = CrtColorFilter.NeutralSaturation;

    [ObservableProperty]
    public partial MonitorScalingMode ScalingMode { get; set; } = MonitorScalingMode.Fit;

    [ObservableProperty]
    public partial int PhosphorDecay { get; set; }

    [ObservableProperty]
    public partial int CrtCurvature { get; set; }

    [ObservableProperty]
    public partial int CrtGlow { get; set; }

    /// <summary>Copies the newest frame when it is newer than <paramref name="version"/>, and updates the version.</summary>
    protected abstract bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height);

    /// <summary>A private copy of the newest frame, for a screenshot.</summary>
    protected abstract bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height);

    /// <summary>False shows the picture with the 4:3 shape of the CRT; true keeps pixels square.</summary>
    protected virtual bool HasSquarePixels => false;

    /// <summary>False for a phosphor mode that the machine already produces itself.</summary>
    protected virtual bool FiltersPhosphor(MonitorPhosphorMode mode) => true;

    /// <summary>Whether a screenshot gets the same frame blending as the screen.</summary>
    protected virtual bool BlendsScreenshots => true;

    /// <summary>A display option changed (not raised by <see cref="InitializeDisplayOptions"/>).</summary>
    protected virtual void OnDisplayOptionChanged(string propertyName)
    {
        if (ChangesPicture(propertyName))
        {
            RedrawScreen();
        }
    }

    /// <summary>True for the options that change the picture itself, so the frame must be drawn again.</summary>
    protected static bool ChangesPicture(string propertyName) =>
        propertyName is nameof(PhosphorMode) or nameof(EnableFrameBlending) or nameof(CrtStrength) or nameof(ColorBleed) or nameof(Saturation) or nameof(PhosphorDecay);

    /// <summary>Sets the options a machine starts with, without drawing.</summary>
    protected void InitializeDisplayOptions(bool frameBlending, MonitorPhosphorMode phosphorMode)
    {
        _initializingDisplay = true;
        EnableFrameBlending = frameBlending;
        PhosphorMode = phosphorMode;
        _initializingDisplay = false;
    }

    /// <summary>The next present draws the current frame again.</summary>
    protected void InvalidateFrame() => _presentedVersion = -1;

    /// <summary>For a machine that was reset or replaced: also forget the blended history.</summary>
    protected void ResetFrameHistory()
    {
        _presentedVersion = -1;
        _frameBlender.Reset();
    }

    /// <summary>Also drop the bitmap, so that the next frame makes a new one.</summary>
    protected void DiscardScreen()
    {
        _screenBitmap = null;
        ResetFrameHistory();
    }

    /// <summary>For power off: nothing stays on screen.</summary>
    protected void ClearPicture()
    {
        ScreenImage = null;
        DiscardScreen();
    }

    protected void RedrawScreen()
    {
        InvalidateFrame();
        DispatchUi(PresentFrame);
    }

    /// <summary>Draws the newest frame. UI thread only.</summary>
    protected void PresentFrame()
    {
        if (!IsPoweredOn || !TryCopyPublishedFrame(ref _presentedVersion, ref _publishedFrame, out int width, out int height))
        {
            return;
        }

        int pixelCount = width * height;
        if (_presentFrame.Length != pixelCount)
        {
            _presentFrame = new uint[pixelCount];
        }

        _frameBlender.Push(_publishedFrame.AsSpan(0, pixelCount), _presentedVersion);
        _frameBlender.Compose(EnableFrameBlending, PhosphorDecay, _presentFrame.AsSpan(0, pixelCount));
        ApplyPicture(_presentFrame.AsSpan(0, pixelCount), width);

        if (_screenBitmap is null || _screenBitmap.PixelWidth != width || _screenBitmap.PixelHeight != height)
        {
            // The vertical DPI gives the picture its shape at no cost in processor time.
            double dpiY = HasSquarePixels ? 96.0 : 96.0 * (height * 4.0) / (width * 3.0);
            _screenBitmap = new WriteableBitmap(width, height, 96.0, dpiY, PixelFormats.Bgra32, null);
            ScreenImage = _screenBitmap;
        }

        _screenBitmap.WritePixels(new Int32Rect(0, 0, width, height), _presentFrame, width * 4, 0);
    }

    /// <summary>The frame as the screen shows it, ready to be saved.</summary>
    protected bool TryComposeScreenshot(out uint[] pixels, out int width, out int height)
    {
        if (!TryCopyFrameForCapture(out pixels, out width, out height))
        {
            return false;
        }

        int pixelCount = width * height;
        // Only on screen is the last presented frame the current one: off screen nothing is presented and it is old.
        if (BlendsScreenshots && IsOnScreen && _frameBlender.PixelCount == pixelCount)
        {
            _frameBlender.Compose(EnableFrameBlending, pixels.AsSpan(0, pixelCount));
        }

        ApplyPicture(pixels.AsSpan(0, pixelCount), width);
        return true;
    }

    // CRT colour first, then the monitor tint: a green or amber monitor shows its own colour last.
    private void ApplyPicture(Span<uint> pixels, int width)
    {
        CrtColorFilter.Apply(pixels, width, CrtStrength, ColorBleed, Saturation);
        if (FiltersPhosphor(PhosphorMode))
        {
            PngFrameExporter.ApplyPhosphorFilter(pixels, PhosphorMode);
        }
    }

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value) => RaiseDisplayOptionChanged(nameof(PhosphorMode));

    partial void OnEnableFrameBlendingChanged(bool value) => RaiseDisplayOptionChanged(nameof(EnableFrameBlending));

    partial void OnShowScanlinesChanged(bool value) => RaiseDisplayOptionChanged(nameof(ShowScanlines));

    partial void OnCrtStrengthChanged(int value) => RaiseDisplayOptionChanged(nameof(CrtStrength));

    partial void OnColorBleedChanged(int value) => RaiseDisplayOptionChanged(nameof(ColorBleed));

    partial void OnSaturationChanged(int value) => RaiseDisplayOptionChanged(nameof(Saturation));

    partial void OnScalingModeChanged(MonitorScalingMode value) => RaiseDisplayOptionChanged(nameof(ScalingMode));

    partial void OnPhosphorDecayChanged(int value) => RaiseDisplayOptionChanged(nameof(PhosphorDecay));

    partial void OnCrtCurvatureChanged(int value) => RaiseDisplayOptionChanged(nameof(CrtCurvature));

    partial void OnCrtGlowChanged(int value) => RaiseDisplayOptionChanged(nameof(CrtGlow));

    private void RaiseDisplayOptionChanged(string propertyName)
    {
        if (!_initializingDisplay)
        {
            OnDisplayOptionChanged(propertyName);
        }
    }
}
