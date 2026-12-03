using WpfApp4.ViewModels.Emulator;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64OnScreenKeyboardTests
{
    /// <summary>Records the matrix the keyboard presses; a key is down while its line is true.</summary>
    private sealed class FakeSink : IC64OnScreenKeySink
    {
        private readonly bool[,] _down = new bool[8, 8];

        public int RestorePulses { get; private set; }

        public List<(int Row, int Column, bool Pressed)> Calls { get; } = [];

        public void SetMatrixKey(int row, int column, bool pressed)
        {
            _down[row, column] = pressed;
            Calls.Add((row, column, pressed));
        }

        public void PulseRestore() => RestorePulses++;

        public bool IsDown(int row, int column) => _down[row, column];

        public bool AnyDown()
        {
            for (var row = 0; row < 8; row++)
            {
                for (var column = 0; column < 8; column++)
                {
                    if (_down[row, column]) return true;
                }
            }

            return false;
        }
    }

    /// <summary>The hold is released only when the test says so, so a press can be looked at while it is down.</summary>
    private sealed class ManualHold
    {
        private readonly List<TaskCompletionSource> _pending = [];

        public List<TimeSpan> Requested { get; } = [];

        public Task Delay(TimeSpan time)
        {
            Requested.Add(time);
            var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending.Add(waiter);
            return waiter.Task;
        }

        public int Pending => _pending.Count;

        /// <summary>Lets the oldest hold end.</summary>
        public void ReleaseOldest()
        {
            var waiter = _pending[0];
            _pending.RemoveAt(0);
            waiter.SetResult();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(5);
        Assert.True(condition(), "The condition did not come true in time.");
    }

    private static C64OnScreenKeyboardViewModel Create(FakeSink sink, ManualHold? hold = null)
    {
        Func<TimeSpan, Task> delay = hold is null ? _ => Task.CompletedTask : hold.Delay;
        return new(sink, resourceKey => resourceKey, delay);
    }

    [Fact]
    public void KeyIds_AreUniqueAndCoverTheKeysOfTheRealKeyboard()
    {
        var keyboard = Create(new FakeSink());

        Assert.Equal(keyboard.KeyIds.Count, keyboard.KeyIds.Distinct(StringComparer.Ordinal).Count());
        foreach (var id in new[] { "A", "D1", "D0", "RETURN", "RUN_STOP", "SPACE", "DEL", "HOME", "CBM", "CTRL", "SHIFT", "RESTORE", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "CRSR_UP", "CRSR_DOWN", "CRSR_LEFT", "CRSR_RIGHT" })
        {
            Assert.Contains(id, keyboard.KeyIds);
        }
    }

    [Theory]
    [InlineData("A", 1, 2, false)]
    [InlineData("Z", 1, 4, false)]
    [InlineData("X", 2, 7, false)]
    [InlineData("Q", 7, 6, false)]
    [InlineData("D1", 7, 0, false)]
    [InlineData("D2", 7, 3, false)]
    [InlineData("D0", 4, 3, false)]
    [InlineData("PLUS", 5, 0, false)]
    [InlineData("MINUS", 5, 3, false)]
    [InlineData("POUND", 6, 0, false)]
    [InlineData("ARROW_LEFT", 7, 1, false)]
    [InlineData("UP_ARROW", 6, 6, false)]
    [InlineData("AT", 5, 6, false)]
    [InlineData("ASTERISK", 6, 1, false)]
    [InlineData("COLON", 5, 5, false)]
    [InlineData("SEMICOLON", 6, 2, false)]
    [InlineData("EQUALS", 6, 5, false)]
    [InlineData("COMMA", 5, 7, false)]
    [InlineData("PERIOD", 5, 4, false)]
    [InlineData("SLASH", 6, 7, false)]
    [InlineData("SPACE", 7, 4, false)]
    [InlineData("RETURN", 0, 1, false)]
    [InlineData("DEL", 0, 0, false)]
    [InlineData("HOME", 6, 3, false)]
    [InlineData("RUN_STOP", 7, 7, false)]
    [InlineData("F1", 0, 4, false)]
    [InlineData("F2", 0, 4, true)]
    [InlineData("F3", 0, 5, false)]
    [InlineData("F4", 0, 5, true)]
    [InlineData("F5", 0, 6, false)]
    [InlineData("F6", 0, 6, true)]
    [InlineData("F7", 0, 3, false)]
    [InlineData("F8", 0, 3, true)]
    [InlineData("CRSR_DOWN", 0, 7, false)]
    [InlineData("CRSR_UP", 0, 7, true)]
    [InlineData("CRSR_RIGHT", 0, 2, false)]
    [InlineData("CRSR_LEFT", 0, 2, true)]
    public async Task Key_PressesItsMatrixPosition_ForTheHoldTime_WithShiftWhereTheKeyNeedsIt(string id, int row, int column, bool needsShift)
    {
        FakeSink sink = new();
        ManualHold hold = new();
        var keyboard = Create(sink, hold);

        Assert.True(keyboard.Press(id));

        Assert.True(sink.IsDown(row, column));
        Assert.Equal(needsShift, sink.IsDown(1, 7));
        Assert.Equal(C64OnScreenKeyboardViewModel.HoldTime, hold.Requested.Single());

        hold.ReleaseOldest();
        await WaitUntilAsync(() => !sink.AnyDown());
    }

    [Fact]
    public async Task Shift_IsSticky_HeldAcrossKeyPresses_UntilPressedAgain()
    {
        FakeSink sink = new();
        ManualHold hold = new();
        var keyboard = Create(sink, hold);

        Assert.True(keyboard.Press("SHIFT"));
        Assert.True(keyboard.IsShiftLatched);
        Assert.True(sink.IsDown(1, 7));

        Assert.True(keyboard.Press("A"));
        Assert.True(sink.IsDown(1, 2));
        hold.ReleaseOldest();
        await WaitUntilAsync(() => !sink.IsDown(1, 2));
        Assert.True(sink.IsDown(1, 7), "The latched SHIFT must stay down after a key is released.");

        Assert.True(keyboard.Press("SHIFT"));
        Assert.False(keyboard.IsShiftLatched);
        Assert.False(sink.IsDown(1, 7));
    }

    [Fact]
    public void Cbm_AndCtrl_AreStickyToo()
    {
        FakeSink sink = new();
        var keyboard = Create(sink);

        keyboard.Press("CBM");
        keyboard.Press("CTRL");

        Assert.True(sink.IsDown(7, 5));
        Assert.True(sink.IsDown(7, 2));
        keyboard.Press("CBM");
        Assert.False(sink.IsDown(7, 5));
        Assert.True(sink.IsDown(7, 2));
    }

    [Fact]
    public async Task Overlapping_PressesOfOneKey_DoNotReleaseTheLaterOne()
    {
        FakeSink sink = new();
        ManualHold hold = new();
        var keyboard = Create(sink, hold);

        keyboard.Press("A");
        keyboard.Press("A");
        hold.ReleaseOldest();
        await WaitUntilAsync(() => hold.Pending == 1);

        Assert.True(sink.IsDown(1, 2), "The second press still holds the key.");

        hold.ReleaseOldest();
        await WaitUntilAsync(() => !sink.IsDown(1, 2));
    }

    [Fact]
    public void Restore_PulsesRestore_AndDoesNotTouchTheMatrix()
    {
        FakeSink sink = new();
        var keyboard = Create(sink);

        Assert.True(keyboard.Press("RESTORE"));

        Assert.Equal(1, sink.RestorePulses);
        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void UnknownKey_IsRefusedWithoutAnyPress()
    {
        FakeSink sink = new();
        var keyboard = Create(sink);

        Assert.False(keyboard.Press("NOPE"));

        Assert.Empty(sink.Calls);
    }

    [Fact]
    public void Visibility_TogglesThroughTheCommand()
    {
        var keyboard = Create(new FakeSink());

        keyboard.ToggleVisibilityCommand.Execute(null);
        Assert.True(keyboard.IsVisible);

        keyboard.ToggleVisibilityCommand.Execute(null);
        Assert.False(keyboard.IsVisible);
    }

    [Fact]
    public void RefreshLegends_TranslatesWordKeys()
    {
        var language = "en";
        var keyboard = new C64OnScreenKeyboardViewModel(
            new FakeSink(),
            resourceKey => resourceKey == "Osk_Key_RunStop" ? language == "en" ? "RUN/STOP" : "BIEG/STOP" : resourceKey,
            _ => Task.CompletedTask);
        var runStop = keyboard.Rows.SelectMany(row => row.Keys).Single(key => key.Id == "RUN_STOP");
        Assert.Equal("RUN/STOP", runStop.Label);

        language = "pl";
        keyboard.RefreshLegends();

        Assert.Equal("BIEG/STOP", runStop.Label);
    }
}
