namespace WpfApp4.Services;

/// <summary>
/// Navigation parameter for opening a specific tab inside <c>HomeViewModel</c> (for example <c>configurator</c>)
/// with an optional tab-specific argument (for example the selected machine key <c>pc-2</c>).
/// </summary>
public sealed record HomeTabNavigationRequest(string TabId, object? TabParameter = null);
