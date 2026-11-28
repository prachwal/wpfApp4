using System.Windows.Input;

namespace WpfApp4.Services;

/// <summary>
/// Modifier keys as seen by emulator keyboard behaviors. Input simulation sets <see cref="Override"/>
/// around synthetic key events, because those cannot change the physical keyboard state.
/// UI thread only.
/// </summary>
public static class InputModifiers
{
    public static ModifierKeys? Override { get; set; }

    public static ModifierKeys Current => Override ?? Keyboard.Modifiers;
}
