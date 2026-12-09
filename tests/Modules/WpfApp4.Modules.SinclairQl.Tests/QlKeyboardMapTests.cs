using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.SinclairQl.Tests;

public sealed class QlKeyboardMapTests
{
    [Theory]
    [InlineData(Key.LeftShift, 7, 0x01)]
    [InlineData(Key.RightShift, 7, 0x01)]
    [InlineData(Key.LeftCtrl, 7, 0x02)]
    [InlineData(Key.RightCtrl, 7, 0x02)]
    [InlineData(Key.LeftAlt, 7, 0x04)]
    [InlineData(Key.RightAlt, 7, 0x04)]
    [InlineData(Key.A, 4, 0x10)] [InlineData(Key.B, 2, 0x10)] [InlineData(Key.C, 2, 0x08)]
    [InlineData(Key.D, 4, 0x40)] [InlineData(Key.E, 6, 0x10)] [InlineData(Key.F, 3, 0x10)]
    [InlineData(Key.G, 3, 0x40)] [InlineData(Key.H, 4, 0x04)] [InlineData(Key.I, 5, 0x04)]
    [InlineData(Key.J, 4, 0x80)] [InlineData(Key.K, 3, 0x04)] [InlineData(Key.L, 4, 0x01)]
    [InlineData(Key.M, 2, 0x40)] [InlineData(Key.N, 7, 0x40)] [InlineData(Key.O, 5, 0x80)]
    [InlineData(Key.P, 4, 0x20)] [InlineData(Key.Q, 6, 0x08)] [InlineData(Key.R, 5, 0x10)]
    [InlineData(Key.S, 3, 0x08)] [InlineData(Key.T, 6, 0x40)] [InlineData(Key.U, 6, 0x80)]
    [InlineData(Key.V, 7, 0x10)] [InlineData(Key.W, 5, 0x02)] [InlineData(Key.X, 7, 0x08)]
    [InlineData(Key.Y, 5, 0x40)] [InlineData(Key.Z, 2, 0x02)]
    [InlineData(Key.D0, 6, 0x20)] [InlineData(Key.D1, 4, 0x08)] [InlineData(Key.D2, 6, 0x02)]
    [InlineData(Key.D3, 4, 0x02)] [InlineData(Key.D4, 0, 0x40)] [InlineData(Key.D5, 0, 0x04)]
    [InlineData(Key.D6, 6, 0x04)] [InlineData(Key.D7, 0, 0x80)] [InlineData(Key.D8, 6, 0x01)]
    [InlineData(Key.D9, 5, 0x01)]
    [InlineData(Key.CapsLock, 3, 0x02)] [InlineData(Key.Tab, 5, 0x08)] [InlineData(Key.Enter, 1, 0x01)]
    [InlineData(Key.Left, 1, 0x02)] [InlineData(Key.Up, 1, 0x04)] [InlineData(Key.Escape, 1, 0x08)]
    [InlineData(Key.Right, 1, 0x10)] [InlineData(Key.Space, 1, 0x40)] [InlineData(Key.Down, 1, 0x80)]
    [InlineData(Key.F4, 0, 0x01)] [InlineData(Key.F1, 0, 0x02)] [InlineData(Key.F2, 0, 0x08)]
    [InlineData(Key.F3, 0, 0x10)] [InlineData(Key.F5, 0, 0x20)]
    [InlineData(Key.OemOpenBrackets, 3, 0x01)] [InlineData(Key.OemCloseBrackets, 2, 0x01)]
    [InlineData(Key.OemMinus, 5, 0x20)] [InlineData(Key.OemPlus, 3, 0x20)] [InlineData(Key.OemPipe, 1, 0x20)]
    [InlineData(Key.OemSemicolon, 3, 0x80)] [InlineData(Key.OemQuotes, 2, 0x80)]
    [InlineData(Key.OemComma, 7, 0x80)] [InlineData(Key.OemPeriod, 2, 0x04)]
    [InlineData(Key.OemQuestion, 7, 0x20)] [InlineData(Key.Oem102, 7, 0x80)] [InlineData(Key.OemTilde, 2, 0x20)]
    public void HostKeyMapsToQLMatrixRowAndBit(Key key, int row, int bit)
    {
        Assert.True(QlKeyboardMap.TryMap(key, out QlKeyPosition position));
        Assert.Equal(row, position.Row);
        Assert.Equal(bit, position.Bit);
    }

    [Fact]
    public void MultipleHostKeysAndJoystickInputsShareRowsAndCanBeReleasedIndependently()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        Assert.True(viewModel.HandleKeyDown(Key.Q, ModifierKeys.None));
        Assert.True(viewModel.HandleKeyDown(Key.E, ModifierKeys.None));
        Assert.True(viewModel.SetJoystick(1, up: true, down: false, left: true, right: false, fire: false));
        Assert.True(viewModel.SetJoystick(2, up: true, down: false, left: false, right: false, fire: true));

        Assert.Equal(0x18, session.GetMatrixRow(6));
        Assert.Equal(0x06, session.GetMatrixRow(1));
        Assert.Equal(0x21, session.GetMatrixRow(0));
        viewModel.HandleKeyUp(Key.Q);
        Assert.Equal(0x10, session.GetMatrixRow(6));
        Assert.True(viewModel.SetJoystick(1, up: false, down: false, left: false, right: false, fire: false));
        Assert.Equal(0x00, session.GetMatrixRow(1));
        Assert.Equal(0x21, session.GetMatrixRow(0));
        Assert.True(viewModel.SetJoystick(2, up: false, down: false, left: false, right: false, fire: false));
        Assert.False(viewModel.SetJoystick(3, false, false, false, false, false));
    }

    [Fact]
    public void F1UpdatesMatrixAndQueuesItsCodeOnceWithoutConfusingItWithDigitNine()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        Assert.True(viewModel.HandleKeyDown(Key.F1, ModifierKeys.None));
        Assert.True(viewModel.HandleKeyDown(Key.F1, ModifierKeys.None));
        Assert.Equal(0x02, session.GetMatrixRow(0));
        Assert.True(session.TypeText("9"));
        Assert.Equal(new ushort[] { 0x39 }, ReadKeyboard(session).Keys);
        Assert.Equal(new ushort[] { 0x10 }, ReadKeyboard(session).TextKeys);

        viewModel.HandleKeyUp(Key.F1);
        Assert.Equal(0x00, session.GetMatrixRow(0));
        session.StepFrame();
        Assert.Equal(0x01, session.GetMatrixRow(5));
        Assert.Equal(new ushort[] { 0x39, 0x10 }, ReadKeyboard(session).Keys);
        session.StepFrame();
        Assert.Equal(0x00, session.GetMatrixRow(5));
        Assert.True(viewModel.HandleKeyDown(Key.F1, ModifierKeys.None));
        Assert.Equal(new ushort[] { 0x39, 0x10, 0x39 }, ReadKeyboard(session).Keys);
    }

    [Fact]
    public void McpShiftChordUsesTheMatrixAndReleasesOnLossOfFocus()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        InputModifiers.Override = ModifierKeys.Shift;
        try
        {
            Assert.True(viewModel.HandleKeyDown(Key.A, ModifierKeys.Shift));
            Assert.Equal(0x01, session.GetMatrixRow(7));
            Assert.Equal(0x10, session.GetMatrixRow(4));
            Assert.Equal(new ushort[] { 0x41C }, ReadKeyboard(session).Keys);
        }
        finally
        {
            InputModifiers.Override = null;
        }
        viewModel.ReleaseKeys();
        Assert.Equal(0x00, session.GetMatrixRow(7));
        Assert.Equal(0x00, session.GetMatrixRow(4));
        Assert.False(ReadKeyboard(session).Held);
    }

    [Fact]
    public void PasteConvertsTextToQlChordsAndCanResumeAfterRestoring()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        Assert.False(session.TypeText("Aż"));
        Assert.Empty(ReadKeyboard(session).TextKeys);
        Assert.True(session.TypeText("PRINT 2+2\r\n"));
        ushort[] strokes = [0x41D, 0x414, 0x412, 0x406, 0x40E, 0x036, 0x009, 0x425, 0x009, 0x030];
        Assert.Equal(strokes, ReadKeyboard(session).TextKeys);
        session.StepFrame();
        byte[] save = session.SaveState();
        Assert.Equal(0x20, session.GetMatrixRow(4));
        Assert.Equal(0x01, session.GetMatrixRow(7));
        session.StepFrame();
        Assert.False(ReadKeyboard(session).Held);
        session.LoadState(save);
        Assert.Equal(0x20, session.GetMatrixRow(4));
        Assert.Equal(0x01, session.GetMatrixRow(7));
        session.StepFrame();
        Assert.Equal(0x00, session.GetMatrixRow(4));
        Assert.Equal(0x00, session.GetMatrixRow(7));
        Assert.Equal(strokes[1..], ReadKeyboard(session).TextKeys);
    }

    private static QlIpcKeyboardSnapshot ReadKeyboard(SinclairQlEmulatorSession session) =>
        JsonSerializer.Deserialize<SinclairQlSaveState>(session.SaveState())!.Machine.Peripheral.Ipc.Keyboard!;

    // Test doubles kept local to avoid a WPF dispatcher or persisted settings.
    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(',', args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(AppTheme.System);
            return Task.FromResult(Current);
        }
    }
}
