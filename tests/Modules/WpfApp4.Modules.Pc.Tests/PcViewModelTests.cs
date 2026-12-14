using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-vm").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly PcEmulatorSession _session;
    private readonly PcViewModel _vm;

    public PcViewModelTests()
    {
        string bios = Path.Combine(_folder, "bios.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        _session = new PcEmulatorSession(name => name == PcEmulatorSession.BiosFile ? bios : null);
        _vm = new PcViewModel(
            _session,
            _settings,
            new StubLocalizationService(),
            profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void MachineId_IsPcAndTheTitleComesFromTheNavigationKey()
    {

        Assert.Equal("pc", _vm.MachineId);
        Assert.Equal("Nav_Pc", _vm.Title);
    }

    [Fact]
    public void Running_ShowsTheProgramOutput()
    {
        _vm.StepSingleFrame();

        Assert.StartsWith("H", _vm.GetStatus().ScreenText!, StringComparison.Ordinal);
    }

    [Fact]
    public void Profiles_AreOfferedAndSelectionIsKept()
    {
        Assert.Equal(16, _vm.AvailableProfileIds.Count);
        Assert.Contains("pc486sx-vga", _vm.AvailableProfileIds);
        Assert.Contains("pc486dx-vga", _vm.AvailableProfileIds);
        Assert.Contains("pc486dx2-vga", _vm.AvailableProfileIds);
        Assert.True(_vm.SelectProfile("pc5160-hercules"));
        Assert.Equal("pc5160-hercules", _vm.SelectedProfileId);
        Assert.False(_vm.SelectProfile("pc5150-xga"));
    }

    [Fact]
    public void DisplayOptionsCorrectThePcFrameToFourByThree()
    {
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(_vm);
        display.ShowScanlines = true;
        display.ScalingMode = MonitorScalingMode.Fit;

        Assert.True(display.ShowScanlines);
        Assert.Equal(MonitorScalingMode.Fit, display.ScalingMode);
        WriteableBitmap image = Assert.IsType<WriteableBitmap>(_vm.ScreenImage);
        Assert.Equal((640, 400), (image.PixelWidth, image.PixelHeight));
        Assert.Equal(96.0 * (400 * 4.0) / (640 * 3.0), image.DpiY, precision: 3);
    }

    [Fact]
    public void CpuArchitecture_IsTheIntel8088()
    {
        Assert.Equal("Intel 8088", _vm.CpuArchitecture);
    }

    [Fact]
    public void Expansions_AreTheCardsOfTheCatalogAndTheWriteEnablesOfBothDrives()
    {
        string[] expected = ["hdc", "drive-a-write", "drive-b-write", "adlib", "sb", "parallel-covox", "game-joystick", "com1", "serial-mouse", "lpt1-printer", "cassette"];

        Assert.Equal(expected, _vm.Expansions.Select(e => e.Id));
        // The cards are part of the configuration (saved with it); only the write enables are saved as copy expansions.
        Assert.Equal(["drive-a-write", "drive-b-write"], _vm.CopyExpansionIds);
        // The serial mouse needs COM1 first, so it reports why it is not available yet.
        Assert.All(_vm.Expansions.Where(e => e.Id != "serial-mouse"), e => Assert.True(e.IsAvailable));
    }

    [Fact]
    public void XtIdeCard_AttachesThroughTheExpansionAndStaysAttached()
    {
        Assert.True(_vm.SetExpansionAttached("hdc", true));

        Assert.True(_vm.HasXtIde);
        Assert.True(_vm.Expansions.Single(e => e.Id == "hdc").IsAttached);
        Assert.True(_vm.SetExpansionAttached("hdc", false));
        Assert.False(_vm.HasXtIde);
    }

    [Fact]
    public void WriteEnable_ChangesTheFlagAndNotTheMachine()
    {
        string disk = Path.Combine(_folder, "work.img");
        File.WriteAllBytes(disk, new byte[368640]);
        Assert.True(_vm.InsertDisk(disk, 0));

        Assert.True(_vm.SetExpansionAttached("drive-a-write", true));

        Assert.True(_vm.IsFloppyAWritable);
        Assert.True(_vm.Expansions.Single(e => e.Id == "drive-a-write").IsAttached);
    }

    [Fact]
    public void InsertDisk_RefusedImage_ReportsTheReasonInTheStatus()
    {
        string junk = Path.Combine(_folder, "junk.img");
        File.WriteAllBytes(junk, new byte[123]);

        Assert.False(_vm.InsertDisk(junk, 0));

        Assert.False(string.IsNullOrEmpty(_vm.StatusMessage));
        Assert.Null(_vm.GetStatus().MountedDiskPath);
    }

    [Fact]
    public void HardDisk_InsertedThroughTheContract_IsSeenInTheHardDiskText()
    {
        Assert.True(_vm.SetExpansionAttached("hdc", true));
        string image = Path.Combine(_folder, "dos.img");
        File.WriteAllBytes(image, new byte[2064384]);

        Assert.True(((IEmulatorHardDiskController)_vm).InsertHardDisk(image, writable: false));

        Assert.Equal("dos.img", _vm.HardDisk!.ImageName);
        Assert.Null(_vm.HardDiskError);
        Assert.Equal("dos.img", _vm.HardDiskText);
    }

    [Fact]
    public void HardDisk_WithoutTheCard_ReportsTheMissingCard()
    {
        string image = Path.Combine(_folder, "dos.img");
        File.WriteAllBytes(image, new byte[2064384]);

        Assert.False(((IEmulatorHardDiskController)_vm).InsertHardDisk(image, writable: false));

        Assert.Equal(_vm.Loc.GetString("Pc_Error_NoHardDisk"), _vm.HardDiskError);
    }

    [Fact]
    public void Commands_FloppyInsertAndEject_UseTheSameRules()
    {
        string disk = Path.Combine(_folder, "b.img");
        File.WriteAllBytes(disk, new byte[368640]);
        Assert.True(_vm.InsertDisk(disk, 1));
        Assert.Equal("b.img", _vm.FloppyBText);

        _vm.EjectFloppyBCommand.Execute(null);

        Assert.Equal(_vm.Loc.GetString("Pc_NoDisk"), _vm.FloppyBText);
    }

    [Fact]
    public void ArrowKeys_AreTakenByTheMachineAsNumericPadScanCodes()
    {
        Assert.Equal(0x48, PcKeyboardMap.ScanCode(Key.Up));
        Assert.Equal(0x50, PcKeyboardMap.ScanCode(Key.Down));
        Assert.Equal(0x4B, PcKeyboardMap.ScanCode(Key.Left));
        Assert.Equal(0x4D, PcKeyboardMap.ScanCode(Key.Right));
        Assert.True(_vm.HandleKeyDown(Key.Down, ModifierKeys.None));
        _vm.HandleKeyUp(Key.Down);
    }

    [Fact]
    public void FunctionKeys_ShouldBeTakenByTheMachineAndOtherKeysLeftToTheTextPath()
    {
        Assert.True(_vm.HandleKeyDown(Key.F1, ModifierKeys.None));
        _vm.HandleKeyUp(Key.F1);
        Assert.False(_vm.HandleKeyDown(Key.A, ModifierKeys.None));
        Assert.Equal(0x3B, PcKeyboardMap.ScanCode(Key.F1));
        Assert.Equal(0x44, PcKeyboardMap.ScanCode(Key.F10));
        Assert.Equal(0, PcKeyboardMap.ScanCode(Key.F11));
    }

    [Fact]
    public void LeftAlt_IsHeldBesideTheNextKey_SoAltF1IsAChord()
    {
        Assert.Equal(0x38, PcKeyboardMap.ModifierScanCode(Key.LeftAlt));
        Assert.Equal(0, PcKeyboardMap.ModifierScanCode(Key.RightAlt)); // AltGr types characters
        Assert.True(_vm.HandleKeyDown(Key.LeftAlt, ModifierKeys.Alt));
        Assert.True(_vm.HandleKeyDown(Key.F1, ModifierKeys.Alt));
        _vm.HandleKeyUp(Key.F1);
        _vm.HandleKeyUp(Key.LeftAlt);
    }

    [Fact]
    public void LeftCtrl_CanBeHeldWithLetterKeys_ForBiosAndDosShortcuts()
    {
        Assert.Equal(0x1D, PcKeyboardMap.ModifierScanCode(Key.LeftCtrl));
        Assert.Equal(0x2E, PcKeyboardMap.ScanCode(Key.C));
        Assert.True(_vm.HandleKeyDown(Key.LeftCtrl, ModifierKeys.Control));
        Assert.True(_vm.HandleKeyDown(Key.C, ModifierKeys.Control));
        _vm.HandleKeyUp(Key.C);
        _vm.HandleKeyUp(Key.LeftCtrl);
    }

    [Fact]
    public void LettersWithoutCtrlOrAlt_StayOnTheTextInputPath()
    {
        Assert.False(_vm.HandleKeyDown(Key.A, ModifierKeys.None));
    }

    [Fact]
    public void AltGr_KeepsTextOnTheTextInputPath()
    {
        Assert.True(_vm.HandleKeyDown(Key.LeftCtrl, ModifierKeys.Control));
        Assert.False(_vm.HandleKeyDown(Key.RightAlt, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.False(_vm.HandleKeyDown(Key.E, ModifierKeys.Control | ModifierKeys.Alt));
        _vm.HandleKeyUp(Key.RightAlt);
        _vm.HandleKeyUp(Key.LeftCtrl);
    }

    [Theory]
    [InlineData("pc5170-ega")]
    [InlineData("pc386-vga")]
    public void AtAnd386Profiles_HaveBuiltInHardDisk_AndDisallowXtIdeToggle(string profileId)
    {
        Assert.False(_vm.HasHardDisk);
        Assert.False(_vm.HasXtIde);
        Assert.True(_vm.CanToggleXtIde);

        Assert.True(_vm.SelectProfile(profileId));

        Assert.True(_vm.HasHardDisk);
        Assert.False(_vm.HasXtIde);
        Assert.False(_vm.CanToggleXtIde);
    }

    [Fact]
    public void DriveActivity_UpdatesOnTickWhenSessionActivityChanges_AndStaysIdleWhenUnchanged()
    {
        // Turn on FDC motor A (0x3F2 <- 0x1C), trigger XT-IDE write (0x30E <- 0x30),
        // spin ~1.1M cycles (past XT-IDE hold time), then turn off motor A (0x3F2 <- 0x0C) and HLT.
        byte[] activityBios =
        [
            0xBA, 0xF2, 0x03, // MOV DX, 03F2h
            0xB0, 0x1C,       // MOV AL, 1Ch
            0xEE,             // OUT DX, AL
            0xBA, 0x0E, 0x03, // MOV DX, 030Eh
            0xB0, 0x30,       // MOV AL, 30h
            0xEE,             // OUT DX, AL
            0xB9, 0xFF, 0xFF, // MOV CX, FFFFh
            0xE2, 0xFE,       // LOOP $
            0xBA, 0xF2, 0x03, // MOV DX, 03F2h
            0xB0, 0x0C,       // MOV AL, 0Ch
            0xEE,             // OUT DX, AL
            0xF4,             // HLT
        ];
        string bios = Path.Combine(_folder, "activity-bios.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(activityBios));
        using PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios : null);
        using PcViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        Assert.True(vm.SetExpansionAttached("hdc", true));
        string hdd = Path.Combine(_folder, "activity.img");
        File.WriteAllBytes(hdd, new byte[2064384]);
        Assert.True(vm.InsertHardDisk(hdd, writable: true));
        Assert.True(vm.Start());

        Assert.Equal(DriveActivity.Idle, vm.FloppyAActivity);
        Assert.Equal(DriveActivity.Idle, vm.HardDiskActivity);

        vm.StepSingleFrame();

        Assert.Equal(DriveActivity.Read, vm.FloppyAActivity);
        Assert.Equal(DriveActivity.Write, vm.HardDiskActivity);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.StepSingleFrame();
        Assert.DoesNotContain(nameof(PcViewModel.FloppyAActivity), changed);
        Assert.DoesNotContain(nameof(PcViewModel.HardDiskActivity), changed);

        for (int i = 0; i < 18; i++)
        {
            vm.StepSingleFrame();
        }

        Assert.Equal(DriveActivity.Idle, vm.FloppyAActivity);
        Assert.Equal(DriveActivity.Idle, vm.HardDiskActivity);

        changed.Clear();
        vm.StepSingleFrame();
        Assert.Equal(DriveActivity.Idle, vm.FloppyAActivity);
        Assert.Equal(DriveActivity.Idle, vm.HardDiskActivity);
        Assert.DoesNotContain(nameof(PcViewModel.FloppyAActivity), changed);
        Assert.DoesNotContain(nameof(PcViewModel.HardDiskActivity), changed);
    }

    [Fact]
    public async Task LptPrinter_EnablesPcPrinterPanelAndPrintout_AndTracksOutputFileText()
    {
        await _vm.Printout.RefreshAsync();
        Assert.False(_vm.PcPrinterPanel.IsAvailable);
        Assert.False(_vm.Printout.IsAvailable);

        Assert.True(_vm.SetExpansionAttached("lpt1-printer", true));
        await _vm.Printout.RefreshAsync();

        Assert.True(_vm.PcPrinterPanel.IsAvailable);
        Assert.True(_vm.Printout.IsAvailable);

        string outputPath = Path.Combine(_folder, "lpt1.txt");
        _vm.SetPrinterOutputFile(outputPath);
        Assert.Equal($"Pc_PrinterFileAttached:{Path.GetFullPath(outputPath)}", _vm.PrinterOutputFileText);

        _vm.SetPrinterOutputFile(null);
        Assert.Equal("Pc_PrinterFileNone", _vm.PrinterOutputFileText);
    }

    [Fact]
    public void Serial_RefreshesOnMachineTick_WhenCom1FittedWithoutMouseAndPortsTabActive()
    {
        TestSerialPeripheral peripheral = new();
        using PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? Path.Combine(_folder, "bios.rom") : null);
        using PcViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), [new TestSerialFactory(peripheral)], profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        Assert.True(vm.Start());
        Assert.True(vm.SetExpansionAttached("com1", true));
        Assert.True(vm.HasCom1);
        Assert.False(vm.HasSerialMouse);
        Assert.True(vm.Serial.AttachSerialDevice("test-serial"));
        Assert.Equal("ready", vm.Serial.StatusText);

        // On tab 0 (Media), OnMachineTick does not refresh Serial.
        peripheral.CurrentStatus = "while-media-tab";
        vm.StepSingleFrame();
        Assert.Equal("ready", vm.Serial.StatusText);

        // Switching to tab 2 (Ports & I/O) refreshes Serial immediately, and subsequent ticks refresh it too.
        vm.ActiveSideTabIndex = 2;
        Assert.Equal("while-media-tab", vm.Serial.StatusText);

        peripheral.CurrentStatus = "on-ports-tick";
        vm.StepSingleFrame();
        Assert.Equal("on-ports-tick", vm.Serial.StatusText);
    }

    [Fact]
    public void HardwareEditor_SetsResetPending_AndRevertOrApplyClearsIt()
    {
        _vm.StepSingleFrame();
        Assert.NotNull(_vm.ActiveConfiguration);
        Assert.False(_vm.ResetPending);
        Assert.False(_vm.HasAdLib);

        ConfigPaletteItem adlib = _vm.HardwareEditor.Palette.Single(p => p.CardId == "adlib");
        _vm.HardwareEditor.SelectedPaletteItem = adlib;
        _vm.HardwareEditor.AddCardCommand.Execute(null);

        Assert.True(_vm.ResetPending);
        MachineConfiguration activeBeforeRevert = _vm.ActiveConfiguration!;

        _vm.RevertConfigurationCommand.Execute(null);

        Assert.False(_vm.ResetPending);
        Assert.Same(activeBeforeRevert, _vm.ActiveConfiguration);
        Assert.False(_vm.HasAdLib);

        _vm.HardwareEditor.SelectedPaletteItem = _vm.HardwareEditor.Palette.Single(p => p.CardId == "adlib");
        _vm.HardwareEditor.AddCardCommand.Execute(null);
        Assert.True(_vm.ResetPending);

        _vm.ApplyConfigurationCommand.Execute(null);

        Assert.False(_vm.ResetPending);
        Assert.True(_vm.HasAdLib);
        Assert.NotSame(activeBeforeRevert, _vm.ActiveConfiguration);
    }

    [Fact]
    public void OnMachineTick_WithNoStateChange_EmitsNoRedundantNotificationsAndKeepsExpansionsInstance()
    {
        _vm.StepSingleFrame();
        IReadOnlyList<EmulatorExpansion> expansionsBefore = _vm.Expansions;

        List<string?> changed = [];
        _vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _vm.StepSingleFrame();
        _vm.StepSingleFrame();

        Assert.DoesNotContain(nameof(PcViewModel.HasCdRom), changed);
        Assert.DoesNotContain(nameof(PcViewModel.HasNetwork), changed);
        Assert.DoesNotContain(nameof(PcViewModel.IsFloppyAWritable), changed);
        Assert.DoesNotContain(nameof(PcViewModel.Expansions), changed);
        Assert.Same(expansionsBefore, _vm.Expansions);
    }

    [Fact]
    public void ShowCommandInput_IsFalse_AndQuickPresetsIncludeNewConfigs()
    {
        Assert.False(_vm.ShowCommandInput);
        string[] presetIds = [.. _vm.HardwareEditor.Presets.Select(p => p.Value)];
        Assert.Contains("pc-386-vga-sb", presetIds);
        Assert.Contains("pc-286-ega-adlib", presetIds);
        Assert.Contains("pc-8086-cga-adlib", presetIds);
    }

    private sealed class TestSerialPeripheral : ISerialPeripheral
    {
        public string CurrentStatus { get; set; } = "ready";
        public string Status => CurrentStatus;
        public void Receive(byte value) { }
        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }
        public void Dispose() { }
    }

    private sealed class TestSerialFactory(TestSerialPeripheral peripheral) : ISerialPeripheralFactory
    {
        public string Id => "test-serial";
        public string NameKey => "TestSerial";
        public ISerialPeripheral Create() => peripheral;
    }
}

/// <summary>Checks that every resource key the module uses exists in both languages.</summary>
public sealed class PcResourceTests
{
    [Fact]
    public void KeysUsedByCodeAndXaml_ExistInBothResx()
    {
        string root = FindRepositoryRoot();
        string en = File.ReadAllText(Path.Combine(root, "src", "WpfApp4", "Resources", "Strings.resx"));
        string pl = File.ReadAllText(Path.Combine(root, "src", "WpfApp4", "Resources", "Strings.pl.resx"));
        string moduleDir = Path.Combine(root, "src", "Modules", "WpfApp4.Modules.Pc");

        IEnumerable<string> files = Directory.EnumerateFiles(moduleDir, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(f => !f.Contains("\\obj\\", StringComparison.Ordinal) && !f.Contains("\\bin\\", StringComparison.Ordinal));
        HashSet<string> keys = [];
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(text, "(?:GetString|Format|Loc\\[)\\(?\\s*\"?(Pc_[A-Za-z0-9_]+|Nav_Pc|Cmd_GoPc)\"?|Loc\\[(Pc_[A-Za-z0-9_]+)\\]"))
            {
                keys.Add(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
            }
        }

        Assert.NotEmpty(keys);
        foreach (string key in keys.Order(StringComparer.Ordinal))
        {
            Assert.True(en.Contains($"<data name=\"{key}\"", StringComparison.Ordinal), $"Strings.resx lacks {key}");
            Assert.True(pl.Contains($"<data name=\"{key}\"", StringComparison.Ordinal), $"Strings.pl.resx lacks {key}");
        }
    }

    [Fact]
    public void CardKeys_ExistInBothResx()
    {
        string root = FindRepositoryRoot();
        string en = File.ReadAllText(Path.Combine(root, "src", "WpfApp4", "Resources", "Strings.resx"));
        string pl = File.ReadAllText(Path.Combine(root, "src", "WpfApp4", "Resources", "Strings.pl.resx"));
        Assert.Contains($"<data name=\"{PcCards.Hdc.Caption}\"", en, StringComparison.Ordinal);
        Assert.Contains($"<data name=\"{PcCards.Hdc.Caption}\"", pl, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "WpfApp4.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("WpfApp4.slnx not found above the test output directory.");
    }
}
