using System.Windows.Input;
using WpfApp4.Modules.Terminal.Services;
using WpfApp4.Terminal.Keyboard;

namespace WpfApp4.Modules.Terminal.Tests;

public sealed class TerminalKeyMapTests
{
    [Theory]
    [InlineData(Key.Up, VtKey.Up)]
    [InlineData(Key.F1, VtKey.Pf1)]
    [InlineData(Key.F4, VtKey.Pf4)]
    [InlineData(Key.NumPad7, VtKey.Keypad7)]
    [InlineData(Key.Back, VtKey.Backspace)]
    public void MappedKeys_GiveTheVtKey(Key key, VtKey expected)
    {
        TerminalKeyMap.TryMap(key, out VtKey mapped).Should().BeTrue();
        mapped.Should().Be(expected);
    }

    [Theory]
    [InlineData(Key.A)]
    [InlineData(Key.D5)]
    [InlineData(Key.Space)]
    public void TextKeys_AreNotMapped(Key key)
    {
        TerminalKeyMap.TryMap(key, out _).Should().BeFalse();
    }
}
