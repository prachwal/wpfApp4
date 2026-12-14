namespace WpfApp4.Modules.Zx81.Services;

/// <summary>
/// A failure the UI shows in the user's language: a resource key and its format arguments — the
/// ZX81 module's counterpart of the ZX Spectrum's <c>ZxError</c>.
/// </summary>
public sealed record Zx81Error(string Key, params object[] Args)
{
    public string? Detail { get; init; }
}
