using WpfApp4.Modules.Terminal.Connections;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.Terminal.Tests;

/// <summary>A connection that only records what the terminal sends and lets the test push bytes in.</summary>
internal sealed class RecordingConnection(string kind = "fake") : ITerminalConnection
{
    public List<byte[]> Sent { get; } = [];

    public bool Started { get; private set; }

    public bool Disposed { get; private set; }

    public string Kind { get; } = kind;

    public event Action<ReadOnlyMemory<byte>>? DataReceived;

    public event Action<string?>? Closed;

    public void Push(ReadOnlySpan<byte> data) => DataReceived?.Invoke(data.ToArray());

    public void Fail(string reason) => Closed?.Invoke(reason);

    public void Start() => Started = true;

    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        Sent.Add(data.ToArray());
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>A font with empty glyphs, so tests need no ROM file.</summary>
internal static class Fonts
{
    public static RasterGlyphFont Synthetic() =>
        new("test-10x10", "Test 10x10", "test", "test.bin", 10, 10, 256, new byte[256 * 10 * 2]);
}

internal sealed class FakeFontSource(RasterGlyphFont font) : IGlyphFontSource
{
    public string Id => "dec-vt100-10x10";

    public string Name => "fake";

    public string SourceFormat => "fake";

    public string AssetFileName => "fake.bin";

    public RasterGlyphFont Load() => font;
}

internal sealed class FakeLocalization : WpfApp4.Services.ILocalizationService
{
    public System.Globalization.CultureInfo CurrentCulture { get; private set; } = System.Globalization.CultureInfo.GetCultureInfo("en-US");
    public string this[string key] => key;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    public event EventHandler<System.Globalization.CultureInfo>? LanguageChanged { add { } remove { } }
    public string GetString(string key) => key;
    public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
    public string GetThemeDisplayName(WpfApp4.Services.AppTheme theme) => theme.ToString();
    public void SetLanguage(string cultureName) => CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
}
