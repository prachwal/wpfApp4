using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Console6502;
using WpfApp4.Modules.Console6502.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Console6502.Tests;

public sealed class Console6502ViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("c6502").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly Console6502ViewModel _vm;

    public Console6502ViewModelTests()
    {
        _vm = new Console6502ViewModel(new Console6502EmulatorSession(), _settings, new StubLocalizationService());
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
        Assert.True(_vm.SaveStateToFile(PathOf("s.c65state")));
        Run();
        Assert.True(_vm.SendText("zzz"));
        Run();

        Assert.True(_vm.LoadStateFromFile(PathOf("s.c65state")));
        Run();

        Assert.Equal("READY\nabc", Screen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"ProfileId\":\"console6502-1mhz\"}")]
    public void BrokenStateFileIsRejectedAndMachineKeepsRunning(string content)
    {
        Run();
        File.WriteAllText(PathOf("bad.c65state"), content);

        Assert.False(_vm.LoadStateFromFile(PathOf("bad.c65state")));

        Assert.True(_vm.SendText("x"));
        Run();
        Assert.Equal("READY\nx", Screen);
    }

    [Fact]
    public void StateWithForeignCpuSnapshotIsRejected()
    {
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("s.c65state")));
        string json = File.ReadAllText(PathOf("s.c65state"));
        string foreign = json.Replace("\"CpuName\":\"", "\"CpuName\":\"other", StringComparison.Ordinal);
        Assert.NotEqual(json, foreign);
        File.WriteAllText(PathOf("s.c65state"), foreign);

        Assert.False(_vm.LoadStateFromFile(PathOf("s.c65state")));
        Assert.Equal("READY", Screen);
    }

    [Fact]
    public void LoadsAndRunsProgramAndRejectsOversizedOne()
    {
        Run();
        // LDA #'X' / STA $D000 / JMP *
        File.WriteAllBytes(PathOf("p.bin"), [0xA9, (byte)'X', 0x8D, 0x00, 0xD0, 0x4C, 0x05, 0x02]);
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
        _ = _vm.ReadMemory(0xD000, 2);
        _ = _vm.DisassembleAt(0xD000, 2);
        Run();
        Assert.Equal("READY\nQ", Screen);

        Assert.True(_vm.ToggleBreakpoint(0xE02A)); // LDA $D000, reached only once input arrived
        Assert.True(_vm.SendText("R"));
        _vm.StepSingleFrame();
        Assert.Equal(0xE02Au, _vm.ReadRegisters().Single(r => r.Name == "PC").Value);
        _vm.StepInstruction();
        Assert.Equal((uint)'R', _vm.ReadRegisters().Single(r => r.Name == "A").Value);
    }

    [Fact]
    public void ProfileSelectionIsPersistedAndResetsMachine()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Assert.False(_vm.SelectProfile("nope"));
        Assert.True(_vm.SelectProfile("console6502-4mhz"));
        Run();

        Assert.Equal("READY", Screen);
        Assert.Equal("console6502-4mhz", _settings.Current.MachineProfiles["console6502"]);
        using Console6502ViewModel restored = new(new Console6502EmulatorSession(), _settings, new StubLocalizationService());
        Assert.Equal("console6502-4mhz", restored.SelectedProfileId);
    }

    [Fact]
    public void ConfigurationAppliesOnResetAndRestoredStateResynchronizesProfile()
    {
        Assert.True(_vm.SaveStateToFile(PathOf("initial.c65state")));
        Assert.True(_vm.SetConfiguration(Console6502Configurations.Catalog.Presets[2]));
        Assert.NotEqual(_vm.Configuration.NumberParameter(MachineConfiguration.ClockParameter), _vm.ActiveConfiguration!.NumberParameter(MachineConfiguration.ClockParameter));
        Assert.True(_vm.Reset());
        Assert.Equal("console6502-4mhz", _vm.SelectedProfileId);
        Assert.Equal(_vm.Configuration.NumberParameter(MachineConfiguration.ClockParameter), _vm.ActiveConfiguration!.NumberParameter(MachineConfiguration.ClockParameter));

        Assert.True(_vm.LoadStateFromFile(PathOf("initial.c65state")));
        Assert.Equal(_vm.SelectedProfileId, _vm.Configuration.Id);
        Assert.Equal(_vm.Configuration.NumberParameter(MachineConfiguration.ClockParameter), _vm.ActiveConfiguration!.NumberParameter(MachineConfiguration.ClockParameter));
    }

    [Fact]
    public void InvalidConfigurationDoesNotReplaceRunningMachine()
    {
        var active = _vm.ActiveConfiguration;
        Assert.True(_vm.SetConfiguration(_vm.Configuration.WithNumberParameter(MachineConfiguration.ClockParameter, 123)));
        Assert.True(_vm.Reset());
        Assert.NotNull(_vm.ConfigurationRefusal);
        Assert.Same(active, _vm.ActiveConfiguration);
        Assert.Equal(active!.Id, _vm.SelectedProfileId);
    }

    [Fact]
    public void PowerOnAppliesPendingConfiguration()
    {
        Assert.True(_vm.PowerOff());
        Assert.True(_vm.SetConfiguration(Console6502Configurations.Catalog.Presets[1]));
        Assert.True(_vm.PowerOn());
        Assert.Equal(_vm.Configuration.Id, _vm.SelectedProfileId);
        Assert.Equal(_vm.Configuration.NumberParameter(MachineConfiguration.ClockParameter), _vm.ActiveConfiguration!.NumberParameter(MachineConfiguration.ClockParameter));
    }

    [Fact]
    public void PowerOffBlocksInputAndPowerOnClearsTheScreen()
    {
        Run();
        Assert.True(_vm.SendText("abc"));
        Run();
        _ = _vm.PowerOff();
        Assert.False(_vm.SendText("x"));
        Assert.False(_vm.SaveStateToFile(PathOf("off.c65state")));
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
        Console6502EmulatorSession session = new();
        _ = session.StepFrame();
        uint[] pixels = new uint[Console6502EmulatorSession.FrameWidth * Console6502EmulatorSession.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        Assert.False(session.TryRender(ref version, pixels));
        uint background = pixels[^1];
        Assert.Contains(pixels.Take(Console6502EmulatorSession.FrameWidth * 16), p => p != background); // "READY"
        Assert.NotEqual(background, pixels[31 * Console6502EmulatorSession.FrameWidth]); // cursor underline, row 1
    }

    [Fact]
    public void KeyboardMapsControlKeysAndHexAddressesParse()
    {
        Assert.Equal("\r", ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.Enter));
        Assert.Equal("\b", ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.Back));
        Assert.Null(ConsoleKeyboardBehavior.MapKey(System.Windows.Input.Key.A));
        Assert.True(Console6502ViewModel.TryParseAddress("$7FfF", out ushort address));
        Assert.Equal(0x7FFF, address);
        Assert.False(Console6502ViewModel.TryParseAddress("10000", out _));
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        Console6502Module module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        IEmulatorRuntimeController controller = provider.GetRequiredService<IEmulatorRuntimeController>();

        Assert.Same(provider.GetRequiredService<Console6502ViewModel>(), controller);
        Assert.Equal("console6502", controller.MachineId);
        Assert.Equal("console6502", module.Id);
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
