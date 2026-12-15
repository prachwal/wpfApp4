using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Modules.Console1802.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Console1802.Tests;

public sealed class Console1802ViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("c1802").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly Console1802ViewModel _vm;

    public Console1802ViewModelTests()
    {
        _vm = new Console1802ViewModel(new Console1802EmulatorSession(), _settings, new StubLocalizationService());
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
        Assert.Equal("READY", Screen);

        Assert.True(_vm.SendText("hello world\n2nd line"));
        Run();

        Assert.Equal("READY\nhello world\n2nd line", Screen);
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
        Assert.True(_vm.SaveStateToFile(PathOf("s.c18state")));
        Run();
        Assert.True(_vm.SendText("zzz"));
        Run();

        Assert.True(_vm.LoadStateFromFile(PathOf("s.c18state")));
        Run();

        Assert.Equal("READY\nabc", Screen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"ProfileId\":\"console1802-1mhz\"}")]
    public void BrokenStateFileIsRejectedAndMachineKeepsRunning(string content)
    {
        Run();
        File.WriteAllText(PathOf("bad.c18state"), content);

        Assert.False(_vm.LoadStateFromFile(PathOf("bad.c18state")));

        Assert.True(_vm.SendText("x"));
        Run();
        Assert.Equal("READY\nx", Screen);
    }

    [Fact]
    public void StateWithForeignCpuSnapshotIsRejected()
    {
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("s.c18state")));
        string json = File.ReadAllText(PathOf("s.c18state"));
        string foreign = json.Replace("\"CpuName\":\"", "\"CpuName\":\"other", StringComparison.Ordinal);
        Assert.NotEqual(json, foreign);
        File.WriteAllText(PathOf("s.c18state"), foreign);

        Assert.False(_vm.LoadStateFromFile(PathOf("s.c18state")));
        Assert.Equal("READY", Screen);
    }

    [Fact]
    public void LoadsAndRunsProgramAndRejectsOversizedOne()
    {
        Run();
        // LDI #$FF, PHI R1, LDI #$00, PLO R1, LDI #'X', STR R1, IDL
        File.WriteAllBytes(PathOf("p.bin"), [0xF8, 0xFF, 0xB1, 0xF8, 0x00, 0xA1, 0xF8, 0x58, 0x51, 0x00]);
        Assert.True(_vm.LoadProgram(PathOf("p.bin"), 0x0200));
        Run(1);
        Assert.Equal("READY\nX", Screen);

        File.WriteAllBytes(PathOf("big.bin"), new byte[0x8001]);
        Assert.False(_vm.LoadProgram(PathOf("big.bin"), 0));
        Assert.NotNull(_vm.ProgramError);
        Assert.False(_vm.LoadProgram(PathOf("p.bin"), 0x7FFF));
        Assert.False(_vm.LoadProgram(PathOf("missing.bin"), 0x0200));
    }

    [Fact]
    public void DebuggerStopsAtBreakpointAndMemoryViewDoesNotEatInput()
    {
        Run();
        Assert.True(_vm.SendText("Q"));
        _ = _vm.ReadMemory(0xFF00, 2);
        _ = _vm.DisassembleAt(0xF000, 2);
        Run();
        Assert.Equal("READY\nQ", Screen);

        Assert.True(_vm.ToggleBreakpoint(0xF026)); // LDN R1, reached only once input arrived
        Assert.True(_vm.SendText("R"));
        _vm.StepSingleFrame();
        Assert.Equal(0xF026u, _vm.ReadRegisters().Single(r => r.Name == "R0").Value);
        _vm.StepInstruction();
        Assert.Equal((uint)'R', _vm.ReadRegisters().Single(r => r.Name == "D").Value);
    }

    [Fact]
    public void ProfileSelectionIsPersistedAndResetsMachine()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Assert.False(_vm.SelectProfile("nope"));
        Assert.True(_vm.SelectProfile("console1802-4mhz"));
        Run();

        Assert.Equal("READY", Screen);
        Assert.Equal("console1802-4mhz", _settings.Current.MachineProfiles["console1802"]);
        using Console1802ViewModel restored = new(new Console1802EmulatorSession(), _settings, new StubLocalizationService());
        Assert.Equal("console1802-4mhz", restored.SelectedProfileId);
    }

    [Fact]
    public void PowerOffBlocksInputAndPowerOnClearsTheScreen()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Run();
        _ = _vm.PowerOff();
        Assert.False(_vm.SendText("x"));
        Assert.False(_vm.SaveStateToFile(PathOf("off.c18state")));
        _ = _vm.PowerOn();
        Run();
        Assert.Equal("READY", Screen);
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
        Console1802EmulatorSession session = new();
        _ = session.StepFrame();
        uint[] pixels = new uint[Console1802EmulatorSession.FrameWidth * Console1802EmulatorSession.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        Assert.False(session.TryRender(ref version, pixels));
        uint background = pixels[^1];
        Assert.Contains(pixels.Take(Console1802EmulatorSession.FrameWidth * 16), p => p != background); // "READY"
        Assert.NotEqual(background, pixels[31 * Console1802EmulatorSession.FrameWidth]); // cursor underline, row 1
    }

    [Fact]
    public void KeyboardMapsControlKeysAndHexAddressesParse()
    {
        Assert.Equal("\r", ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.Enter));
        Assert.Equal("\b", ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.Back));
        Assert.Null(ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.A));
        Assert.True(Console1802ViewModel.TryParseAddress("$7FfF", out ushort address));
        Assert.Equal(0x7FFF, address);
        Assert.False(Console1802ViewModel.TryParseAddress("10000", out _));
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        Console1802Module module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        IEmulatorRuntimeController controller = provider.GetRequiredService<IEmulatorRuntimeController>();

        Assert.Same(provider.GetRequiredService<Console1802ViewModel>(), controller);
        Assert.Equal("console1802", controller.MachineId);
        Assert.Equal("console1802", module.Id);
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
