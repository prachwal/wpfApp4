using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Modules.Plus4.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Plus4.Tests;

/// <summary>Needs the real ROMs in the ignored <c>roms/plus4</c> folder.</summary>
public sealed class Plus4RomFactAttribute : FactAttribute
{
    public Plus4RomFactAttribute()
    {
        using Plus4EmulatorSession session = new();
        if (!session.HasMachine)
        {
            Skip = "No Plus/4 ROMs in roms/plus4.";
        }
    }
}

public sealed class Plus4ViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("plus4").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        _owned.ForEach(item => item.Dispose());
        Directory.Delete(_folder, recursive: true);
    }

    private Plus4ViewModel Create(Plus4EmulatorSession session, IGamepadInputService? gamepad = null)
    {
        Plus4ViewModel vm = new(session, _settings, new StubLocalizationService(), gamepad);
        _owned.Add(vm);
        _owned.Add(session);
        _ = vm.Start();
        return vm;
    }

    private static void Run(Plus4ViewModel vm, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            vm.StepSingleFrame();
        }
    }

    private static string Screen(Plus4ViewModel vm) => vm.GetStatus().ScreenText!;

    private static void AssertScreen(Plus4ViewModel vm, string expected) =>
        Assert.True(Screen(vm).Contains(expected, StringComparison.Ordinal), $"Missing '{expected}' on:\n{Screen(vm)}");

    private Plus4ViewModel Booted(IGamepadInputService? gamepad = null)
    {
        Plus4ViewModel vm = Create(new Plus4EmulatorSession(), gamepad);
        Run(vm, 200);
        return vm;
    }

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public void MissingRomConfigurationIsRefused()
    {
        Plus4ViewModel vm = Create(new Plus4EmulatorSession(_ => null));
        var active = vm.ActiveConfiguration;
        Assert.False(vm.RomSets.Check("plus4", "pal")!.IsAvailable);
        Assert.Contains("kernal", vm.RomSets.Check("plus4", "pal")!.Missing);
        Assert.True(vm.SetConfiguration(Plus4Configurations.For("c16-pal")));
        Assert.True(vm.Reset());
        Assert.NotNull(vm.ConfigurationRefusal);
        Assert.Same(active, vm.ActiveConfiguration);
    }

    [Plus4RomFact]
    public void ConfigurationAppliesBoardOnReset()
    {
        Plus4EmulatorSession session = new();
        Plus4ViewModel vm = Create(session);
        Assert.True(vm.SetConfiguration(Plus4Configurations.For("c16-pal")));
        Assert.True(vm.Reset());
        Assert.Equal("c16-pal", session.SelectedProfileId);
        Assert.Equal("c16", vm.ActiveConfiguration!.BoardKey);
    }

    [Fact]
    public void WithoutRoms_ShouldSayWhatIsMissingAndStayHarmless()
    {
        Plus4ViewModel vm = Create(new Plus4EmulatorSession(_ => null));

        Assert.StartsWith("Plus4_RomMissingFormat", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(Plus4EmulatorSession.PalKernalRomFile, vm.StatusMessage, StringComparison.Ordinal);
        Run(vm, 3);
        Assert.False(vm.SendText("x"));
        Assert.Empty(vm.ReadRegisters());
        Assert.False(((IEmulatorStateController)vm).QuickSave());
        Assert.False(vm.StartWavRecording(PathOf("a.wav")));
        Assert.False(vm.SelectProfile("c16-pal"));
    }

    [Fact]
    public void TwoJoystickPorts_AndNoHardwareBesidesTheDiskWriteSwitchAndThePrinters()
    {
        Plus4ViewModel vm = Create(new Plus4EmulatorSession(_ => null));

        Assert.Equal([1, 2], vm.JoystickPorts);
        Assert.True(vm.SetJoystick(2, true, false, false, false, false));
        Assert.False(vm.SetJoystick(3, true, false, false, false, false));
        Assert.Equal(["disk-write"], vm.Expansions.Select(e => e.Id).Where(id => !id.StartsWith("printer-", StringComparison.Ordinal)));
        Assert.False(vm.SetExpansionAttached("ram-2000", true));
        vm.GamepadPort = 3;
        Assert.Equal(1, vm.GamepadPort);
    }

    [Plus4RomFact]
    public void BootsToBasic_AndRunsATypedCommand()
    {
        Plus4ViewModel vm = Booted();
        AssertScreen(vm, "60671 BYTES FREE");

        Assert.True(vm.SendText("PRINT 6*7\r"));
        Run(vm, 100);

        AssertScreen(vm, "42");
    }

    [Plus4RomFact]
    public void EveryModelBoots_WithItsOwnRamAndVideoStandard()
    {
        Plus4EmulatorSession session = new();
        Plus4ViewModel vm = Create(session);
        foreach ((string profile, string free, int fps) in new[]
        {
            ("c16-pal", "12277 BYTES FREE", 50),
            ("c116-pal", "12277 BYTES FREE", 50),
            ("c16-ntsc", "12277 BYTES FREE", 60),
            ("plus4-ntsc", "60671 BYTES FREE", 60),
        })
        {
            if (session.MissingRoms(profile).Count > 0)
            {
                continue;
            }

            Assert.True(vm.SelectProfile(profile));
            Run(vm, 200);

            AssertScreen(vm, free);
            Assert.Equal(fps, session.FramesPerSecond);
            Assert.Equal(profile.StartsWith("plus4", StringComparison.Ordinal), session.HasFunctionRoms);
        }
    }

    [Plus4RomFact]
    public void StateRoundTripsAcrossAnotherModel()
    {
        Plus4ViewModel vm = Booted();
        _ = vm.SendText("A=123\r");
        Run(vm, 60);
        Assert.True(vm.SaveStateToFile(PathOf("a.p4state")));

        Assert.True(vm.SelectProfile("c16-pal"));
        Assert.True(vm.LoadStateFromFile(PathOf("a.p4state")));
        _ = vm.SendText("PRINT A\r");
        Run(vm, 100);

        Assert.Equal("plus4-pal", vm.SelectedProfileId);
        AssertScreen(vm, "123");
    }

    [Plus4RomFact]
    public void BrokenStateIsRefused_AndTheMachineKeepsRunning()
    {
        Plus4ViewModel vm = Booted();
        File.WriteAllText(PathOf("bad.p4state"), "{\"Version\":1,\"ProfileId\":\"plus4-pal\",\"TotalCycles\":0,\"Sections\":{}}");

        Assert.False(vm.LoadStateFromFile(PathOf("bad.p4state")));

        AssertScreen(vm, "READY.");
    }

    [Plus4RomFact]
    public void SaveWritesTheDiskOnlyWhenWritingIsAllowed()
    {
        Plus4ViewModel vm = Booted();
        string disk = PathOf("blank.d64");
        WpfApp4.Emu.Machines.Commodore.D64Image.CreateBlank(35, "TEST").Save(disk);
        byte[] blank = File.ReadAllBytes(disk);

        Assert.True(vm.InsertDisk(disk));
        _ = vm.SendText("10 PRINT 1\rSAVE\"A\",8\r");
        Run(vm, 300);
        Assert.Equal(blank, File.ReadAllBytes(disk));

        Assert.True(vm.SetExpansionAttached("disk-write", true));
        _ = vm.SendText("SAVE\"B\",8\r");
        Run(vm, 300);
        Assert.NotEqual(blank, File.ReadAllBytes(disk));
        Assert.Equal(disk, vm.GetStatus().MountedDiskPath);
    }

    [Plus4RomFact]
    public void CartridgeBlocksStateSaving_UntilItIsRemoved()
    {
        Plus4ViewModel vm = Booted();
        string low = PathOf("game.c1l");
        string high = PathOf("game.c1h");
        File.WriteAllBytes(low, new byte[0x4000]);
        File.WriteAllBytes(high, new byte[0x4000]);

        Assert.True(vm.InsertCartridgeFiles([low, high]));
        Assert.True(vm.IsCartridgeInserted);
        Assert.False(((IEmulatorStateController)vm).QuickSave());
        Assert.Equal("Emulator_StateUnsupportedStatus", vm.StatusMessage);

        Assert.True(vm.EjectCartridge());
        Run(vm, 200);
        Assert.True(((IEmulatorStateController)vm).QuickSave());
    }

    [Plus4RomFact]
    public void NewTapeIsWritable_AndAnExistingOneIsProtected()
    {
        Plus4ViewModel vm = Booted();
        string tape = PathOf("new.tap");

        Assert.True(vm.LoadTape(tape));
        Assert.True(vm.TapeControl("record"));
        Assert.True(vm.TapeControl("eject"));
        Assert.True(vm.LoadTape(tape));
        Assert.False(vm.TapeControl("record"));
        Assert.Equal("Cbm_TapeProtected", vm.StatusMessage);
    }

    /// <summary>BASIC 3.5 reads the sticks through the TED keyboard latch; each port is selected on its own.</summary>
    [Plus4RomFact]
    public void GamepadAndRemoteJoystickAreSeenByBasicJoyOnTheirPorts()
    {
        StubGamepad pad = new();
        Plus4ViewModel vm = Booted(pad);
        vm.GamepadPort = 2;

        // A held stick disturbs keyboard scanning (the lines are shared, as on the real machine), so the whole line is
        // typed first and the sticks are pressed while its delay loop runs. A key takes about 8 frames.
        _ = vm.SendText("FORI=1TO3000:NEXT:PRINT\"J\";JOY(2);JOY(1)\r");
        Run(vm, 380);
        Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: false));
        pad.Buttons = GamepadButtons.DPadRight;
        Run(vm, 500);

        // JOY: 1 up, 3 right.
        AssertScreen(vm, "J 3  1");
    }

    [Plus4RomFact]
    public void SoundCanBeRecordedToWav()
    {
        Plus4EmulatorSession session = new();
        Plus4ViewModel vm = Create(session);
        Assert.True(vm.StartWavRecording(PathOf("sound.wav")));
        Run(vm, 10);
        _ = session.ReadAudioSamples(new short[4096]);

        Assert.NotNull(vm.StopWavRecording());

        Assert.True(new FileInfo(PathOf("sound.wav")).Length > 44);
    }

    /// <summary>
    /// BASIC 3.5 types the definition of a function key: F1 starts the built-in programs on a Plus/4 and types GRAPHIC on a C16.
    /// </summary>
    [Plus4RomFact]
    public void FunctionKeyTypesItsDefinitionOfTheModel()
    {
        Plus4ViewModel vm = Booted();
        Assert.True(vm.SelectProfile("c16-pal"));
        Run(vm, 200);

        Assert.True(vm.SendText("{F1}"));
        Run(vm, 100);

        AssertScreen(vm, "GRAPHIC");
        Assert.True(vm.SelectProfile("plus4-pal"));
        Run(vm, 200);
        Assert.True(vm.SendText("{F1}"));
        Run(vm, 40);
        AssertScreen(vm, "SYS1525");
    }

    [Plus4RomFact]
    public void ControlAndCommodoreKeysReachBasic_AlsoWhenHeldOnTheHost()
    {
        Plus4ViewModel vm = Booted();
        _ = vm.SendText("10 GETKEYA$:PRINT ASC(A$);:GOTO10\rRUN\r");
        Run(vm, 400);

        Assert.True(vm.SendText("{CTRL+3}{CBM+A}"));
        Run(vm, 100);
        Assert.True(vm.HandleKeyDown(Key.Tab, ModifierKeys.None));
        vm.TypeText("3");
        Run(vm, 40);
        vm.HandleKeyUp(Key.Tab);
        vm.TypeText("3");
        Run(vm, 40);

        AssertScreen(vm, "28  176  28  51");
    }

    [Fact]
    public void ThereIsNoRestoreKey()
    {
        Plus4ViewModel vm = Create(new Plus4EmulatorSession(_ => null));

        Assert.False(vm.HandleKeyDown(Key.PageUp, ModifierKeys.None));
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService>(new StubLocalizationService());
        new Plus4Module().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<Plus4ViewModel>(provider.GetRequiredService<IEmulatorRuntimeController>());
    }

    [Plus4RomFact]
    public void MultipleGamepadSlotsDrivePort1AndPort2Simultaneously()
    {
        _ = _settings.SaveAsync(_settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<WpfApp4.Services.GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["plus4"] =
                [
                    new WpfApp4.Services.GamepadPortAssignment(1, 0),
                    new WpfApp4.Services.GamepadPortAssignment(2, 1)
                ]
            }
        });

        StubGamepad pad = new();
        Plus4ViewModel vm = Booted(pad);

        _ = vm.SendText("FORI=1TO3000:NEXT:PRINT\"J\";JOY(1);JOY(2)\r");
        Run(vm, 380);
        pad.ButtonsBySlot[0] = GamepadButtons.DPadUp;
        pad.ButtonsBySlot[1] = GamepadButtons.DPadRight;
        Run(vm, 500);

        AssertScreen(vm, "J 1  3");
    }

    private sealed class StubGamepad : IGamepadInputService
    {
        public GamepadButtons Buttons { get; set; }
        public Dictionary<int, GamepadButtons> ButtonsBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            new(true, slotIndex, ButtonsBySlot.TryGetValue(slotIndex, out GamepadButtons b) ? b : Buttons, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [0, 1];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }
}
