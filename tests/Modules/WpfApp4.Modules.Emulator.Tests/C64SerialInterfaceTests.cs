using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Windows.Threading;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.ViewModels.Emulator;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64SerialInterfaceTests
{
    internal sealed class StubLocalizationService : ILocalizationService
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

    internal sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => @"C:\Temp\settings.json";
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) { Current = UserSettings.CreateDefault(AppTheme.System); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
    }

    /// <summary>A minimal 8 KB game cartridge (EXROM high, GAME low) written to a temporary .crt file.</summary>
    private static string WriteGameCartridge()
    {
        var header = new byte[0x40];
        Encoding.ASCII.GetBytes("C64 CARTRIDGE   ").CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0x10), 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0x14), 0x0100);
        header[0x18] = 1;
        header[0x19] = 0;
        var chip = new byte[16 + 0x2000];
        Encoding.ASCII.GetBytes("CHIP").CopyTo(chip, 0);
        BinaryPrimitives.WriteUInt32BigEndian(chip.AsSpan(4), (uint)chip.Length);
        BinaryPrimitives.WriteUInt16BigEndian(chip.AsSpan(12), 0x8000);
        BinaryPrimitives.WriteUInt16BigEndian(chip.AsSpan(14), 0x2000);
        Array.Fill<byte>(chip, 0x5A, 16, 0x2000);
        string path = Path.Combine(Path.GetTempPath(), $"c64-serial-test-{Guid.NewGuid():N}.crt");
        File.WriteAllBytes(path, [.. header, .. chip]);
        return path;
    }

    private static string TempStatePath() => Path.Combine(Path.GetTempPath(), $"c64-serial-test-{Guid.NewGuid():N}.c64state");

    private static EmulatorViewModel CreateViewModel(C64EmulatorSession session, params ISerialPeripheralFactory[] devices) =>
        new(session, new StubUserSettingsService(), new StubLocalizationService(), null, devices);

    [Fact]
    public void RrNetConflictsWithGameCartridgesInBothDirections()
    {
        using C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        string file = WriteGameCartridge();
        try
        {
            Assert.True(vm.SetExpansionAttached("rrnet", true));
            Assert.False(vm.InsertCartridge(file));
            Assert.Equal("Emulator_RrNetRemoveFirst", vm.CartridgeSlot.ErrorMessage);
            Assert.True(vm.IsRrNetAttached);
            Assert.False(vm.IsCartridgeInserted);
            Assert.True(vm.SetExpansionAttached("rrnet", false));
            Assert.True(vm.InsertCartridge(file));
            Assert.False(vm.SetExpansionAttached("rrnet", true));
            Assert.True(vm.IsCartridgeInserted);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void RrNetStateRefusal_ReportsSpecificReason()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);
        session.StepFrame();
        Assert.True(vm.SetExpansionAttached("rrnet", true));
        Assert.False(((IEmulatorStateController)vm).QuickSave());
        Assert.Equal("Emulator_StateRrNetUnavailable", ((IEmulatorStateRefusal)vm).LastStateRefusal);
    }

    [Fact]
    public void RrNetExpansion_AttachesAndDetachesThroughViewModel()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);
        Assert.True(vm.SetExpansionAttached("rrnet", true));
        Assert.True(vm.IsRrNetAttached);
        Assert.Contains("rrnet", vm.CopyExpansionIds);
        Assert.True(vm.SetExpansionAttached("rrnet", false));
        Assert.False(vm.IsRrNetAttached);
    }

    /// <summary>
    /// A rebuild while the machine runs (emulation thread and UI timer alive) takes the running branch of the reconfigure,
    /// which must still refresh the drive panel. The UI timer needs a dispatcher on this thread.
    /// </summary>
    [Fact]
    public void SerialInterfaceChangeWhileRunning_DropsTheDiskFromTheDrivePanel()
    {
        // xUnit runs the test on a worker thread. The dispatcher must belong to a thread of its own, as the app's UI thread does.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SerialInterfaceChangeWhileRunningOnItsThread();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void SerialInterfaceChangeWhileRunningOnItsThread()
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        try
        {
            C64EmulatorSession session = new();
            session.EnsureInitialized();
            using EmulatorViewModel vm = CreateViewModel(session);
            string disk = Path.Combine(Path.GetTempPath(), $"c64-serial-test-{Guid.NewGuid():N}.d64");
            try
            {
                D64Image.CreateBlank().Save(disk);
                Assert.True(vm.PowerOn());
                Assert.True(vm.Drive1541.LoadDiskFromPath(disk));
                Assert.True(vm.Drive1541.HasDisk);
                List<string> changed = [];
                vm.Drive1541.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);

                Assert.True(vm.Serial.SelectSerialInterface("swiftlink-de"));

                Assert.False(vm.Drive1541.HasDisk);
                Assert.Contains(nameof(Drive1541ViewModel.HasDisk), changed);
            }
            finally
            {
                File.Delete(disk);
            }
        }
        finally
        {
            dispatcher.InvokeShutdown();
        }
    }

    [Fact]
    public void SerialInterfaceChangeWhilePoweredOff_DropsTheDiskFromTheDrivePanel()
    {
        C64EmulatorSession session = new();
        session.EnsureInitialized();
        using EmulatorViewModel vm = CreateViewModel(session);
        string disk = Path.Combine(Path.GetTempPath(), $"c64-serial-test-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(disk);
            vm.PowerOff();
            Assert.True(vm.Drive1541.LoadDiskFromPath(disk));
            Assert.True(vm.Drive1541.HasDisk);

            Assert.True(vm.Serial.SelectSerialInterface("swiftlink-de"));

            Assert.False(vm.Drive1541.HasDisk);
        }
        finally
        {
            File.Delete(disk);
        }
    }

    [Fact]
    public void SerialInterface_DefaultsToUserPort_AndListsEveryChoice()
    {
        using EmulatorViewModel vm = CreateViewModel(new C64EmulatorSession());

        Assert.Equal("userport", vm.Serial.SerialInterface);
        Assert.Equal(SerialInterfaceIds.C64, vm.Serial.SerialInterfaces.Select(o => o.Id).ToArray());
        Assert.Equal(SerialInterfaceIds.C64, ((ISerialInterfaceSelector)vm).InterfaceIds);
        Assert.Equal("userport", vm.Serial.SelectedSerialInterfaceId);
    }

    [Fact]
    public void SelectSerialInterface_SwiftLink_PutsTheAcia_OnTheBusAndServesIt()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);

        Assert.True(vm.Serial.SelectSerialInterface("swiftlink-de"));

        Assert.Equal("swiftlink-de", vm.Serial.SerialInterface);
        Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
        session.StepFrame();
        Assert.True(session.ServesSerialPort);
        Assert.False(vm.CartridgeSlot.HasCartridge);
    }

    [Fact]
    public void SendText_LongerThanTheKeyboardQueue_IsRefusedWhole()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        session.EnsureInitialized();

        Assert.False(vm.SendText(new string('A', 300)));
        Assert.True(vm.SendText(new string('A', 256))); // nothing of the refused text was queued
    }

    [Fact]
    public void SelectSerialInterface_UnknownId_ReturnsFalseAndKeepsTheChoice()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);

        Assert.False(vm.Serial.SelectSerialInterface("swiftlink-xx"));
        Assert.False(vm.Serial.SelectSerialInterface(string.Empty));

        Assert.Equal("userport", vm.Serial.SerialInterface);
        Assert.Equal(C64SerialInterface.UserPort, session.SerialInterface);
    }

    [Fact]
    public void SelectSerialInterface_SurvivesRegionChange()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        vm.Serial.SelectSerialInterface("swiftlink-de");

        vm.SelectedRegion = TvStandard.Ntsc;

        Assert.Equal("swiftlink-de", vm.Serial.SerialInterface);
        Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
    }

    [Fact]
    public void GameCartridge_InsertedWithSwiftLink_SetsTheInterfaceToNone_AndTheSessionStopsServingTheDeadAcia()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        vm.Serial.SelectSerialInterface("swiftlink-de");
        string cart = WriteGameCartridge();
        try
        {
            Assert.True(vm.CartridgeSlot.LoadCartridgeFromPath(cart));

            Assert.Equal("none", vm.Serial.SerialInterface);
            Assert.True(vm.CartridgeSlot.HasCartridge);
            Assert.False(session.InstalledCartridge is SwiftLinkCartridge);
            session.StepFrame();
            Assert.False(session.ServesSerialPort);
        }
        finally
        {
            File.Delete(cart);
        }
    }

    [Fact]
    public void SelectSwiftLink_WithGameInserted_RebuildsWithoutTheGame_AndEmptiesThePanel()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        string cart = WriteGameCartridge();
        try
        {
            Assert.True(vm.CartridgeSlot.LoadCartridgeFromPath(cart));
            Assert.Equal("userport", vm.Serial.SerialInterface);

            Assert.True(vm.Serial.SelectSerialInterface("swiftlink-df"));

            Assert.Equal("swiftlink-df", vm.Serial.SerialInterface);
            Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
            Assert.False(vm.CartridgeSlot.HasCartridge);
        }
        finally
        {
            File.Delete(cart);
        }
    }

    [Fact]
    public void EjectInThePanel_DoesNotRemoveTheSwiftLinkCartridge()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        vm.Serial.SelectSerialInterface("swiftlink-de");

        vm.CartridgeSlot.EjectCommand.Execute(null);

        Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
        Assert.Equal("swiftlink-de", vm.Serial.SerialInterface);
    }

    [Fact]
    public void SelectSerialInterface_DuringTransfer_DoesNotThrowOrHang()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session, new TerminalPeripheralFactory());
        Assert.True(vm.Serial.AttachSerialDevice("terminal"));
        session.StepFrame();
        Assert.True(vm.Serial.SendSerial("HELLO\r"));

        // Change the interface straight after queueing text, then keep stepping through the rebuilt machines.
        Assert.True(vm.Serial.SelectSerialInterface("swiftlink-de"));
        Assert.True(vm.Serial.SendSerial("AGAIN\r"));
        for (int i = 0; i < 20; i++) session.StepFrame();
        Assert.True(vm.Serial.SelectSerialInterface("turbo232-df"));
        for (int i = 0; i < 20; i++) session.StepFrame();
        Assert.True(vm.Serial.SelectSerialInterface("userport"));
        for (int i = 0; i < 20; i++) session.StepFrame();

        Assert.Equal("userport", vm.Serial.SerialInterface);
        Assert.True(session.ServesSerialPort);
    }

    [Fact]
    public void SaveState_WithSerialInterface_RefusesCleanlyAndWritesNothing()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        vm.Serial.SelectSerialInterface("swiftlink-de");
        session.StepFrame();
        string file = TempStatePath();

        IEmulatorStateController state = vm;
        Assert.False(state.QuickSave());
        Assert.Equal("Emulator_StateSerialInterfaceUnavailable", vm.ActionStatusText);
        Assert.False(state.SaveStateToFile(file));
        Assert.Equal("Emulator_StateSerialInterfaceUnavailable", vm.ActionStatusText);
        Assert.False(File.Exists(file));
        Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
    }

    [Fact]
    public void LoadState_WithSerialInterface_RefusesCleanlyAndLeavesTheMachineUnchanged()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        IEmulatorStateController state = vm;
        string file = TempStatePath();
        try
        {
            session.StepFrame();
            Assert.True(state.QuickSave());
            Assert.True(state.SaveStateToFile(file));

            vm.Serial.SelectSerialInterface("swiftlink-de");
            session.StepFrame();
            long cycles = session.TotalCycles;

            Assert.False(state.QuickLoad());
            Assert.Equal("Emulator_StateSerialInterfaceUnavailable", vm.ActionStatusText);
            Assert.False(state.LoadStateFromFile(file));
            Assert.Equal("Emulator_StateSerialInterfaceUnavailable", vm.ActionStatusText);

            Assert.Equal(cycles, session.TotalCycles);
            Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
            Assert.Equal("swiftlink-de", vm.Serial.SerialInterface);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void StateRefusal_GivesTheReason_UntilASaveWorks()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        IEmulatorStateController state = vm;
        IEmulatorStateRefusal refusal = vm;
        session.StepFrame();

        vm.Serial.SelectSerialInterface("swiftlink-de");
        session.StepFrame();
        Assert.False(state.QuickSave());
        Assert.Equal("Emulator_StateSerialInterfaceUnavailable", refusal.LastStateRefusal);

        vm.Serial.SelectSerialInterface("userport");
        session.StepFrame();
        Assert.True(state.QuickSave());
        Assert.Null(refusal.LastStateRefusal);
    }

    [Fact]
    public void SerialInterfaceChoice_IsSavedPerMachine_AndRestoredOnTheNextStart()
    {
        StubUserSettingsService settings = new();
        using (EmulatorViewModel first = new(new C64EmulatorSession(), settings, new StubLocalizationService()))
        {
            first.Serial.SelectSerialInterface("up9600");
        }

        Assert.Equal("up9600", settings.Current.MachineProfiles["c64.serial-interface"]);

        using EmulatorViewModel firstAgain = new(new C64EmulatorSession(), settings, new StubLocalizationService());
        Assert.Equal("up9600", firstAgain.Serial.SerialInterface);
    }

    [Fact]
    public void SaveAndLoad_WithGameCartridge_RefuseCleanly()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        IEmulatorStateController state = vm;
        string cart = WriteGameCartridge();
        string file = TempStatePath();
        try
        {
            Assert.True(state.QuickSave());
            Assert.True(vm.CartridgeSlot.LoadCartridgeFromPath(cart));

            Assert.False(state.QuickSave());
            Assert.Equal("Emulator_StateCartridgeUnavailable", vm.ActionStatusText);
            Assert.False(state.SaveStateToFile(file));
            Assert.False(state.QuickLoad());
            Assert.False(state.LoadStateFromFile(file));
            Assert.True(vm.CartridgeSlot.HasCartridge);
        }
        finally
        {
            File.Delete(cart);
            File.Delete(file);
        }
    }

    [Fact]
    public void GameCartridgeInserted_RefreshesTheInterfaceComboBox_WithoutAnyTimer()
    {
        using EmulatorViewModel vm = CreateViewModel(new C64EmulatorSession());
        vm.Serial.SelectSerialInterface("swiftlink-de");
        List<string> raised = [];
        vm.Serial.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SerialPortViewModel.SelectedSerialInterfaceId)) raised.Add(vm.Serial.SelectedSerialInterfaceId);
        };
        string cart = WriteGameCartridge();
        try
        {
            // No UI timer runs here (tests and a stopped machine), so the insert itself must refresh the panel.
            Assert.True(vm.CartridgeSlot.LoadCartridgeFromPath(cart));

            Assert.Contains("none", raised);
            Assert.Equal("none", vm.Serial.SelectedSerialInterfaceId);
        }
        finally
        {
            File.Delete(cart);
        }
    }

    [Fact]
    public void SerialPortWithoutAChoice_ListsNoInterfacesAndRefusesToSelect()
    {
        using SerialPortViewModel serial = new(new SerialLink([]), new StubLocalizationService(), () => true);

        Assert.Empty(serial.SerialInterfaces);
        Assert.Null(serial.SerialInterface);
        Assert.False(serial.SelectSerialInterface("swiftlink-de"));
    }

    [Fact]
    public void InvalidCartridge_KeepsTheInterface()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        vm.Serial.SelectSerialInterface("swiftlink-de");
        string bad = Path.Combine(Path.GetTempPath(), $"c64-serial-test-{Guid.NewGuid():N}.crt");
        File.WriteAllBytes(bad, new byte[100]); // too short to be a CRT file
        try
        {
            Assert.False(vm.CartridgeSlot.LoadCartridgeFromPath(bad));

            Assert.Equal("swiftlink-de", vm.Serial.SerialInterface);
            Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
            Assert.False(vm.CartridgeSlot.HasCartridge);
        }
        finally
        {
            File.Delete(bad);
        }
    }

    [Fact]
    public void QuickSave_StillLoads_AfterRefusedLoads_AndAfterSwitchingBackToUserPort()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        IEmulatorStateController state = vm;
        session.StepFrame();
        Assert.True(state.QuickSave());

        vm.Serial.SelectSerialInterface("swiftlink-de");
        session.StepFrame();
        Assert.False(state.QuickLoad());
        Assert.False(state.QuickLoad());

        vm.Serial.SelectSerialInterface("userport");
        session.StepFrame();
        Assert.True(state.QuickLoad());
        Assert.Equal("userport", vm.Serial.SerialInterface);
    }

    [Fact]
    public void SidProfileAndPowerChanges_KeepTheInterface()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        vm.Serial.SelectSerialInterface("swiftlink-df");

        vm.SelectedSidModel = SidModel.Mos8580;
        Assert.Equal("swiftlink-df", vm.Serial.SerialInterface);

        Assert.True(vm.SelectProfile("builtin"));
        Assert.Equal("swiftlink-df", vm.Serial.SerialInterface);

        Assert.True(vm.PowerOn());
        Assert.True(vm.PowerOff());
        Assert.True(vm.PowerOn());
        Assert.Equal("swiftlink-df", vm.Serial.SerialInterface);
        Assert.Equal(C64SerialInterface.SwiftLinkDf, session.SerialInterface);
        Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
    }

    [Theory]
    [InlineData("swiftlink-de", false, false)]
    [InlineData("swiftlink-df", true, false)]
    [InlineData("turbo232-de", false, true)]
    [InlineData("turbo232-df", true, true)]
    public void SwiftLinkAndTurboIds_FitTheMatchingCartridge_AndSurviveAReset(string id, bool io2, bool turbo)
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        Assert.True(vm.Serial.SelectSerialInterface(id));

        SwiftLinkCartridge cartridge = Assert.IsType<SwiftLinkCartridge>(session.InstalledCartridge);
        Assert.Equal(turbo ? "Turbo232" : "SwiftLink-232", cartridge.Name);
        // The ACIA answers on $DF00 only for the I/O2 variants; on $DE00 the read is open bus ($FF).
        Assert.Equal(io2, cartridge.ReadIo2(1) != 0xFF);

        session.Reset();
        session.StepFrame();
        Assert.Same(cartridge, session.InstalledCartridge);
        Assert.True(session.ServesSerialPort);
        Assert.Equal(id, vm.Serial.SerialInterface);
    }

    [Fact]
    public void NoneInterface_CanBeSteppedAndReset()
    {
        C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        Assert.True(vm.Serial.SelectSerialInterface("none"));

        for (int i = 0; i < 20; i++) session.StepFrame();
        session.Reset();
        session.StepFrame();

        Assert.Equal("none", vm.Serial.SerialInterface);
        Assert.False(session.ServesSerialPort);
        Assert.Null(session.InstalledCartridge);
    }

    /// <summary>The interface stays "none" after the game is ejected, so the status line must say what happened.</summary>
    [Theory]
    [InlineData("swiftlink-de", true)]
    [InlineData("userport", false)]
    public void GameCartridge_SaysWhenItReplacesTheSerialInterface(string interfaceId, bool replaced)
    {
        using EmulatorViewModel vm = CreateViewModel(new C64EmulatorSession());
        vm.Serial.SelectSerialInterface(interfaceId);
        string cart = WriteGameCartridge();
        try
        {
            Assert.True(vm.InsertCartridge(cart));

            Assert.Equal(replaced, vm.ActionStatusText == "Emulator_SerialInterfaceReplacedByCartridge");
        }
        finally
        {
            File.Delete(cart);
        }
    }

    /// <summary>A remembered SwiftLink stops save states from the first second; the user did not just choose it, so say it at start.</summary>
    [Theory]
    [InlineData("swiftlink-de", true)]
    [InlineData("up9600", false)]
    public async Task RememberedInterface_ThatBlocksSaveStates_IsExplainedAtStart(string saved, bool explained)
    {
        StubUserSettingsService settings = new();
        await settings.UpdateAsync(s => s with
        {
            MachineProfiles = new Dictionary<string, string>(s.MachineProfiles, StringComparer.OrdinalIgnoreCase) { ["c64.serial-interface"] = saved },
        });

        using EmulatorViewModel vm = new(new C64EmulatorSession(), settings, new StubLocalizationService(), null, []);

        Assert.Equal(explained, vm.ActionStatusText == "Emulator_StateSerialInterfaceUnavailable");
    }

    [Fact]
    public void WiC64CopyRestoresItsPortWhileAnotherCopyUsesRs232()
    {
        StubUserSettingsService settings = new();
        MachineCopy second = new() { Number = 2 };
        using (C64EmulatorSession session = new())
        using (EmulatorViewModel vm = new(session, settings, new StubLocalizationService(), machineCopy: second))
        {
            Assert.True(vm.Serial.SelectSerialInterface("none"));
            Assert.True(vm.SetExpansionAttached("wic64", true));
            Assert.Contains("wic64", vm.CopyExpansionIds);
        }
        using C64EmulatorSession firstSession = new();
        using EmulatorViewModel first = new(firstSession, settings, new StubLocalizationService());
        Assert.True(first.Serial.SelectSerialInterface("up9600"));
        using C64EmulatorSession restoredSession = new();
        using EmulatorViewModel restored = new(restoredSession, settings, new StubLocalizationService(), machineCopy: second);
        Assert.True(((IEmulatorStateController)restored).QuickSave());
        Assert.True(restored.SetExpansionAttached("wic64", true));
        Assert.False(((IEmulatorStateController)restored).QuickLoad());
        Assert.Equal("Emulator_StateWiC64Unavailable", ((IEmulatorStateRefusal)restored).LastStateRefusal);
        Assert.True(restored.SetExpansionAttached("wic64", false));
        Assert.True(restored.Serial.SelectSerialInterface("userport"));
    }

    [Fact]
    public void WiC64ExpansionKeepsDiskAndRejectsConflictingSerialAndSaveState()
    {
        using C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        Assert.False(vm.SetExpansionAttached("wic64", true));
        Assert.True(vm.Serial.SelectSerialInterface("none"));
        string disk = Path.Combine(Path.GetTempPath(), $"wic64-test-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(disk);
            vm.PowerOff();
            Assert.True(vm.Drive1541.LoadDiskFromPath(disk));
            Assert.True(vm.SetExpansionAttached("wic64", true));
            Assert.True(session.WiC64Attached);
            Assert.True(vm.Drive1541.HasDisk);
            Assert.True(vm.Expansions.Single(e => e.Id == "wic64").IsAttached);
            Assert.False(vm.Serial.SelectSerialInterface("userport"));
            Assert.Throws<InvalidOperationException>(session.CaptureSaveState);
            Assert.True(vm.SetExpansionAttached("wic64", false));
            Assert.True(vm.Drive1541.HasDisk);
        }
        finally { File.Delete(disk); }
    }

}
