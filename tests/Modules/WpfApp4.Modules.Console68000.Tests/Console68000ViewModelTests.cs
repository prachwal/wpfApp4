using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Modules.Console68000.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Console68000.Tests;

public sealed class Console68000ViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("c68000").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly Console68000ViewModel _vm;

    public Console68000ViewModelTests()
    {
        _vm = new Console68000ViewModel(new Console68000EmulatorSession(), _settings, new StubLocalizationService());
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private void Run(int frames = 10)
    {
        for (int i = 0; i < frames; i++)
        {
            _vm.StepSingleFrame();
        }
    }

    private string Screen => _vm.GetStatus().ScreenText!;

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public void BootsAndEchoesTypedText()
    {
        Run();
        Assert.Equal("Motorola 68000", _vm.CpuArchitecture);
        Assert.Equal("68000>", Screen);

        Assert.True(_vm.SendText("hello world"));
        Run();

        Assert.Contains("hello world", Screen);
    }

    [Fact]
    public void LongInputIsNotDropped()
    {
        Run();
        Assert.True(_vm.SendText(new string('a', 1000)));
        Run(30);
        Assert.Equal(1000, Screen.Count(c => c == 'a'));
    }

    [Fact]
    public void SaveStateRestoresScreenAndPendingInput()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Assert.True(_vm.SaveStateToFile(PathOf("s.c68state")));
        Run();
        Assert.True(_vm.SendText("zzz"));
        Run();

        Assert.True(_vm.LoadStateFromFile(PathOf("s.c68state")));
        Run();

        Assert.Contains("abc", Screen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"ProfileId\":\"console68000-1mhz\"}")]
    public void BrokenStateFileIsRejectedAndMachineKeepsRunning(string content)
    {
        Run();
        File.WriteAllText(PathOf("bad.c68state"), content);

        Assert.False(_vm.LoadStateFromFile(PathOf("bad.c68state")));

        Assert.True(_vm.SendText("x"));
        Run();
        Assert.Contains("x", Screen);
    }

    [Fact]
    public void StateWithForeignCpuSnapshotIsRejected()
    {
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("s.c68state")));
        string json = File.ReadAllText(PathOf("s.c68state"));
        string foreign = json.Replace("\"CpuName\":\"", "\"CpuName\":\"other", StringComparison.Ordinal);
        Assert.NotEqual(json, foreign);
        File.WriteAllText(PathOf("s.c68state"), foreign);

        Assert.False(_vm.LoadStateFromFile(PathOf("s.c68state")));
        Assert.Equal("68000>", Screen);
    }

    [Fact]
    public void LoadsAndRunsProgramAndRejectsOversizedOne()
    {
        Run();
        // MOVE.B #'X',$FF0000 / STOP #$2700
        File.WriteAllBytes(PathOf("p.bin"), [0x13, 0xFC, 0, (byte)'X', 0, 0xFF, 0, 0, 0x4E, 0x72, 0x27, 0]);
        Assert.True(_vm.LoadProgram(PathOf("p.bin"), 0x0200));
        Run(1);
        Assert.Contains("X", Screen);

        File.WriteAllBytes(PathOf("big.bin"), new byte[0x100001]);
        Assert.False(_vm.LoadProgram(PathOf("big.bin"), 0x1000));
        Assert.NotNull(_vm.ProgramError);
        Assert.False(_vm.LoadProgram(PathOf("missing.bin"), 0x0200));
    }

    [Fact]
    public void DebuggerCanInspectMemoryAndToggleBreakpoints()
    {
        Run();
        Assert.True(_vm.SendText("Q"));
        _ = _vm.ReadMemory(0x1000, 2);
        _ = _vm.DisassembleAt(0xF000, 2);
        Run();
        Assert.Contains("Q", Screen);
        Assert.True(_vm.ToggleBreakpoint(0x1000));
        Assert.Contains((ushort)0x1000, _vm.GetBreakpoints());
    }

    [Fact]
    public void ProfileSelectionIsPersistedAndResetsMachine()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Assert.False(_vm.SelectProfile("nope"));
        Assert.True(_vm.SelectProfile("console68000-8mhz"));
        Run();

        Assert.Equal("68000>", Screen);
        Assert.Equal("console68000-8mhz", _settings.Current.MachineProfiles["console68000"]);
        using Console68000ViewModel restored = new(new Console68000EmulatorSession(), _settings, new StubLocalizationService());
        Assert.Equal("console68000-8mhz", restored.SelectedProfileId);
    }

    [Fact]
    public void PowerOffBlocksInputAndPowerOnClearsTheScreen()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Run();
        _ = _vm.PowerOff();
        Assert.False(_vm.SendText("x"));
        Assert.False(_vm.SaveStateToFile(PathOf("off.c68state")));
        _ = _vm.PowerOn();
        Run();
        Assert.Equal("68000>", Screen);
    }

    [Fact]
    public void ScreenshotIsAPngAndSoundIsNotAvailable()
    {
        Run();
        Assert.True(_vm.SaveScreenshotToFile(PathOf("s.png")));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(PathOf("s.png")).Take(4).ToArray());
        Assert.False(_vm.StartWavRecording(PathOf("s.wav")));
        Assert.NotNull(_vm.ScreenImage);
    }

    [Fact]
    public void RendererDrawsRetroFontPixelsAndCursor()
    {
        Console68000EmulatorSession session = new();
        _ = session.StepFrame();
        uint[] pixels = new uint[Console68000EmulatorSession.FrameWidth * Console68000EmulatorSession.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        Assert.False(session.TryRender(ref version, pixels));
        uint background = pixels[^1];
        Assert.Contains(pixels.Take(Console68000EmulatorSession.FrameWidth * 16), p => p != background); // "68000>"
        Assert.Contains(pixels, p => p != background);
    }

    [Fact]
    public void KeyboardMapsControlKeysAndHexAddressesParse()
    {
        Assert.Equal("\r", ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.Enter));
        Assert.Equal("\b", ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.Back));
        Assert.Null(ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.A));
        Assert.True(Console68000ViewModel.TryParseAddress("$F00008", out uint address));
        Assert.Equal(0xF00008u, address);
        Assert.False(Console68000ViewModel.TryParseAddress("1000000", out _));
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        Console68000Module module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        IEmulatorRuntimeController controller = provider.GetRequiredService<IEmulatorRuntimeController>();

        Assert.Same(provider.GetRequiredService<Console68000ViewModel>(), controller);
        Assert.Equal("console68000", controller.MachineId);
        Assert.Equal("console68000", module.Id);
    }

    [Fact]
    public void SessionReportsThe68000Architecture()
    {
        Assert.Equal("Motorola 68000", new Console68000EmulatorSession().CpuArchitecture);
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
