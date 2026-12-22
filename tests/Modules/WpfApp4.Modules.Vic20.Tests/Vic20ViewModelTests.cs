using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Modules.Vic20.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Vic20.Tests.Stubs;

namespace WpfApp4.Modules.Vic20.Tests;

/// <summary>Needs the real ROMs in the ignored <c>roms/vic20</c> folder.</summary>
public sealed class Vic20RomFactAttribute : FactAttribute
{
    public Vic20RomFactAttribute()
    {
        using Vic20EmulatorSession session = new();
        if (!session.HasMachine)
        {
            Skip = "No VIC-20 ROMs in roms/vic20.";
        }
    }
}

public sealed class Vic20ViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vic20").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        _owned.ForEach(item => item.Dispose());
        Directory.Delete(_folder, recursive: true);
    }

    private Vic20ViewModel Create(Vic20EmulatorSession session)
    {
        Vic20ViewModel vm = new(session, _settings, new StubLocalizationService());
        _owned.Add(vm);
        _owned.Add(session);
        _ = vm.Start();
        return vm;
    }

    private static void Run(Vic20ViewModel vm, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            vm.StepSingleFrame();
        }
    }

    private static string Screen(Vic20ViewModel vm) => vm.GetStatus().ScreenText!;

    private Vic20ViewModel Booted()
    {
        Vic20ViewModel vm = Create(new Vic20EmulatorSession());
        Run(vm, 150);
        return vm;
    }

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public void MissingRomConfigurationIsRefused()
    {
        Vic20ViewModel vm = Create(new Vic20EmulatorSession(_ => null));
        var active = vm.ActiveConfiguration;
        Assert.False(vm.RomSets.Check("vic20", "pal")!.IsAvailable);
        Assert.Contains("basic", vm.RomSets.Check("vic20", "pal")!.Missing);
        using MachineConfigurationEditorViewModel editor = new(new StubLocalizationService());
        editor.Attach(vm, vm);
        var choice = Assert.Single(editor.BoardParameters, parameter => parameter.Key == "romSet")
            .Options.Single(option => option.Value == "pal");
        Assert.StartsWith("✗", choice.Label, StringComparison.Ordinal);
        Assert.Contains(Vic20EmulatorSession.BasicRomFile, choice.Detail!, StringComparison.Ordinal);
        Assert.Equal("Configurator_RamBlocks", Assert.Single(editor.BoardParameters, parameter => parameter.Key == "ramBlocks").Label);
        Assert.Contains("Configurator_RamBlocks", vm.ConfigurationSummaryText, StringComparison.Ordinal);
        Assert.True(vm.SetConfiguration(Vic20Configurations.For("pal", 2)));
        Assert.True(vm.Reset());
        Assert.NotNull(vm.ConfigurationRefusal);
        Assert.Same(active, vm.ActiveConfiguration);
    }

    [Vic20RomFact]
    public void ConfigurationAppliesRamBlocksOnReset()
    {
        Vic20EmulatorSession session = new();
        Vic20ViewModel vm = Create(session);
        Assert.True(vm.SetConfiguration(Vic20Configurations.For(session.SelectedProfileId, 2)));
        Assert.True(vm.Reset());
        Assert.Equal((Vic20RamBlocks)2, session.RamBlocks);
        Assert.True(vm.HasRam2000);
        Assert.Equal(vm.Configuration, vm.ActiveConfiguration);
    }

    [Fact]
    public void WithoutRoms_ShouldSayWhatIsMissingAndStayHarmless()
    {
        Vic20ViewModel vm = Create(new Vic20EmulatorSession(_ => null));

        Assert.StartsWith("Vic20_RomMissingFormat", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(Vic20EmulatorSession.PalKernalRomFile, vm.StatusMessage, StringComparison.Ordinal);
        Run(vm, 3);
        Assert.False(vm.SendText("x"));
        Assert.Empty(vm.ReadRegisters());
        Assert.False(((IEmulatorStateController)vm).QuickSave());
        Assert.False(vm.StartWavRecording(PathOf("a.wav")));
        Assert.False(vm.SelectProfile(Vic20EmulatorSession.NtscProfileId));
    }

    [Fact]
    public void JoystickHasOnePort_AndUnknownExpansionIsRefused()
    {
        Vic20ViewModel vm = Create(new Vic20EmulatorSession(_ => null));

        Assert.Equal([1], vm.JoystickPorts);
        Assert.False(vm.SetJoystick(2, true, false, false, false, false));
        Assert.False(vm.SetExpansionAttached("ram-6000", true));
    }

    [Vic20RomFact]
    public void BootsToBasic_AndRunsATypedCommand()
    {
        Vic20ViewModel vm = Booted();
        Assert.Contains("3583 BYTES FREE", Screen(vm), StringComparison.Ordinal);

        Assert.True(vm.SendText("PRINT 6*7\r"));
        Run(vm, 100);

        Assert.Contains("42", Screen(vm), StringComparison.Ordinal);
    }

    [Vic20RomFact]
    public void RamBlockRestartsTheMachine_AndIsRememberedForTheNextStart()
    {
        Vic20ViewModel vm = Booted();

        Assert.True(vm.SetExpansionAttached("ram-2000", true));
        Run(vm, 200);

        Assert.True(vm.HasRam2000);
        Assert.Contains("11775 BYTES FREE", Screen(vm), StringComparison.Ordinal);
        Assert.True(Create(new Vic20EmulatorSession()).HasRam2000);
    }

    [Vic20RomFact]
    public void NtscProfileChangesTheFrameRate()
    {
        Vic20EmulatorSession session = new();
        Vic20ViewModel vm = Create(session);
        if (session.MissingRoms(Vic20EmulatorSession.NtscProfileId).Count > 0)
        {
            return;
        }

        Assert.True(vm.SelectProfile(Vic20EmulatorSession.NtscProfileId));

        Assert.Equal(60, session.FramesPerSecond);
    }

    [Vic20RomFact]
    public void StateRoundTripsAcrossAnotherRamSetup()
    {
        Vic20ViewModel vm = Booted();
        _ = vm.SendText("A=123\r");
        Run(vm, 60);
        Assert.True(vm.SaveStateToFile(PathOf("a.v20state")));

        Assert.True(vm.SetExpansionAttached("ram-2000", true));
        Assert.True(vm.LoadStateFromFile(PathOf("a.v20state")));
        _ = vm.SendText("PRINT A\r");
        Run(vm, 60);

        Assert.False(vm.HasRam2000);
        Assert.Contains("123", Screen(vm), StringComparison.Ordinal);
    }

    [Vic20RomFact]
    public void BrokenStateIsRefused_AndTheMachineKeepsRunning()
    {
        Vic20ViewModel vm = Booted();
        File.WriteAllText(PathOf("bad.v20state"), "{\"Version\":1,\"ProfileId\":\"pal\",\"RamBlocks\":0,\"TotalCycles\":0,\"Sections\":{}}");

        Assert.False(vm.LoadStateFromFile(PathOf("bad.v20state")));

        Assert.Contains("READY.", Screen(vm), StringComparison.Ordinal);
    }

    [Vic20RomFact]
    public void SaveWritesTheDiskOnlyWhenWritingIsAllowed()
    {
        Vic20ViewModel vm = Booted();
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

    [Vic20RomFact]
    public void CartridgeBlocksStateSaving_UntilItIsRemoved()
    {
        Vic20ViewModel vm = Booted();
        string cartridge = PathOf("game.bin");
        File.WriteAllBytes(cartridge, new byte[0x2000]);

        Assert.True(vm.InsertCartridge(cartridge));
        Assert.True(vm.IsCartridgeInserted);
        Assert.False(((IEmulatorStateController)vm).QuickSave());
        Assert.Equal("Emulator_StateUnsupportedStatus", vm.StatusMessage);

        Assert.True(vm.EjectCartridge());
        Run(vm, 150);
        Assert.True(((IEmulatorStateController)vm).QuickSave());
    }

    [Vic20RomFact]
    public void NewTapeIsWritable_AndAnExistingOneIsProtected()
    {
        Vic20ViewModel vm = Booted();
        string tape = PathOf("new.tap");

        Assert.True(vm.LoadTape(tape));
        Assert.True(vm.TapeControl("record"));
        Assert.True(vm.TapeControl("eject"));
        Assert.True(vm.LoadTape(tape));
        Assert.False(vm.TapeControl("record"));
        Assert.Equal("Cbm_TapeProtected", vm.StatusMessage);
    }

    [Vic20RomFact]
    public void SoundCanBeRecordedToWav()
    {
        Vic20EmulatorSession session = new();
        Vic20ViewModel vm = Create(session);
        Assert.True(vm.StartWavRecording(PathOf("sound.wav")));
        Run(vm, 10);
        _ = session.ReadAudioSamples(new short[4096]);

        Assert.NotNull(vm.StopWavRecording());

        Assert.True(new FileInfo(PathOf("sound.wav")).Length > 44);
    }

    [Vic20RomFact]
    public void GamepadAndRemoteJoystickReachTheViaPins()
    {
        Vic20EmulatorSession session = new();
        _owned.Add(session);
        Vic20ViewModel vm = new(session, _settings, new StubLocalizationService(),
            new StubGamepad(new GamepadState(true, 0, GamepadButtons.DPadUp, 0, 0, 0, 0, 0, 0)));
        _owned.Add(vm);
        _ = vm.Start();

        Assert.True(vm.SetJoystick(1, up: false, down: false, left: false, right: false, fire: true));
        Run(vm, 1);

        // VIA1 port A at $9111: PA2 up, PA5 fire, active low.
        int portA = vm.ReadMemory(0x911F, 1)[0];
        Assert.Equal(0, portA & 0x24); // up from the pad, fire from the remote
        Assert.Equal(0x08, portA & 0x08); // down is released
    }

    /// <summary>
    /// Right sits on VIA2 PB7, which the KERNAL drives as a keyboard column, so a program sees it only after making
    /// that pin an input (VIC-20 Programmer's Reference Guide, joystick: POKE 37154,127).
    /// </summary>
    [Vic20RomFact]
    public void JoystickRightSharesTheKeyboardPortOfVia2()
    {
        Vic20ViewModel vm = Booted();
        Assert.True(vm.SetJoystick(1, up: false, down: false, left: false, right: true, fire: false));

        _ = vm.SendText("A=PEEK(37152)AND128\r");
        _ = vm.SendText("POKE37154,127:B=PEEK(37152)AND128:POKE37154,255\r");
        _ = vm.SendText("PRINT\"R\";A;B\r");
        Run(vm, 900);

        Assert.True(Screen(vm).Contains("R 128  0", StringComparison.Ordinal), Screen(vm));
    }

    private sealed class StubGamepad(GamepadState state) : IGamepadInputService
    {
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) => state;
        public IReadOnlyList<int> GetConnectedSlots() => [0];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }

    /// <summary>A BASIC loop prints the code of every key the KERNAL delivers.</summary>
    private Vic20ViewModel PrintingKeyCodes()
    {
        Vic20ViewModel vm = Booted();
        _ = vm.SendText("10 GETA$:IFA$=\"\"THEN10\r20 PRINT ASC(A$);:GOTO10\rRUN\r");
        Run(vm, 500);
        return vm;
    }

    [Vic20RomFact]
    public void FunctionControlAndCommodoreKeysReachBasic()
    {
        Vic20ViewModel vm = PrintingKeyCodes();

        Assert.True(vm.SendText("{F1}{F2}{F8}{CTRL+3}{CBM+A}{f7}"));
        Run(vm, 150);

        Assert.Contains("133  137  140  28  176  136", Screen(vm).Replace("\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Vic20RomFact]
    public void HostTabHoldsControl_PageDownHoldsCommodore_UntilReleased()
    {
        Vic20ViewModel vm = PrintingKeyCodes();
        void Type(string text)
        {
            vm.TypeText(text);
            Run(vm, 30);
        }

        Assert.True(vm.HandleKeyDown(Key.Tab, ModifierKeys.None));
        Type("3");
        vm.HandleKeyUp(Key.Tab);
        Assert.True(vm.HandleKeyDown(Key.PageDown, ModifierKeys.None));
        Type("A");
        vm.ReleaseKeys(); // the screen lost the focus with the key still down
        Type("3");
        Assert.True(vm.HandleKeyDown(Key.F1, ModifierKeys.Shift));
        Run(vm, 30);

        Assert.Contains("28  176  51  137", Screen(vm).Replace("\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void HostKeysLeaveApplicationShortcutsAndFocusNavigationAlone()
    {
        Vic20ViewModel vm = Create(new Vic20EmulatorSession(_ => null));

        Assert.False(vm.HandleKeyDown(Key.Tab, ModifierKeys.Shift));
        Assert.False(vm.HandleKeyDown(Key.D1, ModifierKeys.Control));
        Assert.False(vm.HandleKeyDown(Key.F4, ModifierKeys.Alt));
        Assert.False(vm.HandleKeyDown(Key.F9, ModifierKeys.None)); // quick load stays
        Assert.False(vm.HandleKeyDown(Key.A, ModifierKeys.None));
        Assert.True(vm.HandleKeyDown(Key.PageUp, ModifierKeys.None)); // RESTORE
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService>(new StubLocalizationService());
        new Vic20Module().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<Vic20ViewModel>(provider.GetRequiredService<IEmulatorRuntimeController>());
    }
}
