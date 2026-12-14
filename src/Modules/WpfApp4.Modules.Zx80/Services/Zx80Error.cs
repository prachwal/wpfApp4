namespace WpfApp4.Modules.Zx80.Services;

/// <summary>
/// A failure the UI shows in the user's language: a resource key and its format arguments — the
/// ZX80 module's counterpart of the ZX Spectrum's <c>ZxError</c>.
/// </summary>
public sealed record Zx80Error(string Key, params object[] Args)
{
    public string? Detail { get; init; }
}
