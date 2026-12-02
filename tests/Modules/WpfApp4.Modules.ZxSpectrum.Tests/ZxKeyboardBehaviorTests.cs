using System.Windows.Input;
using WpfApp4.Modules.ZxSpectrum.Behaviors;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxKeyboardBehaviorTests
{
    [Theory]
    [InlineData(Key.LeftShift, ModifierKeys.Control)]
    [InlineData(Key.RightShift, ModifierKeys.Control)]
    [InlineData(Key.LeftCtrl, ModifierKeys.Shift)]
    [InlineData(Key.RightCtrl, ModifierKeys.Shift)]
    public void ExtendedModeShiftChord_IsRecognized(Key key, ModifierKeys modifiers)
    {
        Assert.True(ZxKeyboardBehavior.IsExtendedModeShiftChord(key, modifiers));
    }

    [Theory]
    [InlineData(Key.C, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData(Key.LeftShift, ModifierKeys.Alt | ModifierKeys.Control)]
    [InlineData(Key.LeftCtrl, ModifierKeys.None)]
    public void ExtendedModeShiftChord_RejectsOtherShortcuts(Key key, ModifierKeys modifiers)
    {
        Assert.False(ZxKeyboardBehavior.IsExtendedModeShiftChord(key, modifiers));
    }
}
