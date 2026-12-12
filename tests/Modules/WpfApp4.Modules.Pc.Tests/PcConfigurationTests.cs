using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>T17 stage B2: the machine is built from a configuration; a configuration the hardware cannot do is refused, never degraded.</summary>
public sealed class PcConfigurationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-config").FullName;
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        foreach (IDisposable item in _owned)
        {
            item.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private PcEmulatorSession Session()
    {
        string bios = Path.Combine(_folder, $"bios-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios : null);
        _owned.Add(session);
        return session;
    }

    private static readonly string[] FillerCards = ["hdc", "serial", "parallel"];

    private static MachineConfiguration Preset(string id) => PcPresets.All.Single(item => item.Id == id);

    [Fact]
    public void ANewSession_StartsFromTheDefaultBasicPreset_AndBuildsTheMachineFromIt()
    {
        PcEmulatorSession session = Session();

        Assert.Equal(PcModuleConfigurations.DefaultId, session.Configuration.Id);
        Assert.Null(session.ActiveConfiguration);
        Assert.True(session.StepFrame() || session.TotalCycles > 0);
        Assert.Equal(PcModuleConfigurations.DefaultId, session.ActiveConfiguration!.Id);
    }

    [Fact]
    public void OldProfileIds_AreNotAliases()
    {
        PcEmulatorSession session = Session();

        Assert.False(session.SelectProfile("ibm-pc-5150-cga"));
        Assert.False(session.SelectProfile("ibm-pc-xt-5160-ega"));
        Assert.False(session.SelectProfile("ibm-pc-at-5170-vga"));
        Assert.Equal(PcModuleConfigurations.DefaultId, session.SelectedProfileId);
    }

    [Fact]
    public void SelectProfile_LoadsThePresetAndRaisesConfigurationChanged()
    {
        PcEmulatorSession session = Session();
        int raised = 0;
        session.ConfigurationChanged += (_, _) => raised++;

        Assert.True(session.SelectProfile("pc5160-hercules"));

        Assert.Equal("pc5160-hercules", session.Configuration.Id);
        Assert.Equal("ibm-pc-5160", session.Configuration.BoardKey);
        Assert.True(session.IsMonochrome);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void SetConfiguration_RefusesABoardOutsideTheCatalog_AndStoresOtherwise()
    {
        PcEmulatorSession session = Session();

        Assert.False(session.SetConfiguration(Preset("generic-pc-386") with { BoardKey = "no-such-board" }));
        Assert.Equal(PcModuleConfigurations.DefaultId, session.Configuration.Id);
        Assert.True(session.SetConfiguration(Preset("ibm-ps2-30")));
        Assert.Equal("ibm-ps2-30", session.Configuration.Id);
    }

    [Fact]
    public void AConfigurationWithGaps_IsRefusedAtStart_WithTheReasons()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.SetConfiguration(Preset("ibm-pc-5170"))); // AT cassette: at-peripherals gap

        Assert.False(session.StepFrame());

        Assert.Null(session.ActiveConfiguration);
        Assert.Equal(PcEmulatorSession.ErrorConfigUnsupported, session.LastError);
        Assert.NotNull(session.ConfigurationRefusal);
        Assert.Equal([PcMappingGaps.AtPeripherals], session.ConfigurationRefusal!.Items);
    }

    [Fact]
    public void AConfigurationWithErrors_IsRefusedAtStart_WithTheValidatorCodes()
    {
        PcEmulatorSession session = Session();
        MachineConfiguration config = PcModuleConfigurations.FindBasic("pc5150-cga")! with
        {
            Components = [.. PcModuleConfigurations.FindBasic("pc5150-cga")!.Components, new PlacedComponent(CardIds.Mcga)],
        };
        Assert.True(session.SetConfiguration(config));

        Assert.False(session.StepFrame());

        Assert.Equal(PcEmulatorSession.ErrorConfigInvalid, session.LastError);
        Assert.NotEmpty(session.ConfigurationRefusal!.Items);
    }

    [Fact]
    public void ARefusedReset_LeavesTheRunningMachineAlone()
    {
        PcEmulatorSession session = Session();
        _ = session.StepFrame();
        long cycles = session.TotalCycles;
        Assert.True(session.SetConfiguration(Preset("ibm-pc-5170"))); // AT cassette: the at-peripherals gap

        session.PowerCycle();

        Assert.Equal(PcModuleConfigurations.DefaultId, session.ActiveConfiguration!.Id);
        Assert.Equal(PcEmulatorSession.ErrorConfigUnsupported, session.LastError);
        Assert.Equal(cycles, session.TotalCycles);
        Assert.True(session.StepFrame() || session.TotalCycles > cycles);
    }

    [Fact]
    public void AValidConfiguration_TakesEffectAtTheNextReset()
    {
        PcEmulatorSession session = Session();
        _ = session.StepFrame();
        MachineConfiguration next = PcModuleConfigurations.FindBasic("pc5160-mda")!;

        Assert.True(session.SetConfiguration(next));
        Assert.Equal(PcModuleConfigurations.DefaultId, session.ActiveConfiguration!.Id);
        session.Reset();

        Assert.Equal("pc5160-mda", session.ActiveConfiguration!.Id);
        Assert.Null(session.ConfigurationRefusal);
    }

    [Fact]
    public void ADeviceTheConfigurationProvides_IsSwitchedOn()
    {
        PcEmulatorSession session = Session();
        MachineConfiguration withHdc = PcModuleConfigurations.FindBasic("pc5150-cga")! with
        {
            Components = [.. PcModuleConfigurations.FindBasic("pc5150-cga")!.Components, new PlacedComponent(CardIds.Hdc, "slot3")],
        };

        Assert.True(session.SetConfiguration(withHdc));

        Assert.True(session.HasXtIde);
    }

    [Fact]
    public void ViewModel_IsTheConfigurationController_AndShowsWhyAStartWasRefused()
    {
        PcEmulatorSession session = Session();
        StubUserSettingsService settings = new();
        using PcViewModel vm = new(session, settings, new StubLocalizationService(), profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        _owned.Add(vm);
        IEmulatorConfigurationController controller = Assert.IsAssignableFrom<IEmulatorConfigurationController>(vm);
        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Same(PcModuleConfigurations.Catalog, controller.Catalog);
        Assert.True(controller.SetConfiguration(Preset("ibm-pc-5170"))); // AT cassette: refused
        Assert.Contains(nameof(IEmulatorConfigurationController.Configuration), changed);
        Assert.Equal("ibm-pc-5170", controller.Configuration.Id);

        _ = session.StepFrame();
        vm.StepSingleFrame();

        Assert.Contains("Pc_Error_ConfigUnsupported", vm.MachineNoteText, StringComparison.Ordinal);
        Assert.Contains("Pc_Gap_at-peripherals", vm.MachineNoteText, StringComparison.Ordinal);
    }

    [Fact]
    public void XtIdeRomDefault_DoesNotOverlapTheVgaBios()
    {
        MachineConfiguration vgaWithHdc = PcModuleConfigurations.FindBasic("pc5160-vga")! with
        {
            Components = [.. PcModuleConfigurations.FindBasic("pc5160-vga")!.Components, new PlacedComponent(CardIds.Hdc, "slot3")],
        };

        PcStartCheck check = PcStartCheck.Run(vgaWithHdc);

        Assert.True(check.CanStart, string.Join(", ", check.InvalidCodes));
        Assert.Equal(0xCA000, check.Mapping!.Xt!.XtIdeRomAddress);
    }

    /// <summary>The XT-IDE option ROM now sits at CA000h: the real GLaBIOS must still find it. Skipped without the local ROMs.</summary>
    [Theory]
    [InlineData("pc5150-cga")]
    [InlineData("pc5160-vga")]
    public void RealBios_FindsTheXtIdeRomAtItsNewWindow(string profile)
    {
        string? bios = FindLocalRom(Path.Combine("ibm-pc-5150", PcEmulatorSession.BiosFile));
        string? xtIde = FindLocalRom(Path.Combine("ibm-pc-5150", PcEmulatorSession.XtIdeRomFile));
        string? vga = FindLocalRom(Path.Combine("ibm-vga", PcEmulatorSession.VgaOptionRomFile));
        if (bios is null || xtIde is null || (profile.EndsWith("vga", StringComparison.Ordinal) && vga is null))
        {
            return; // skipped: the ROMs are local only
        }

        PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios
            : name == PcEmulatorSession.XtIdeRomFile ? xtIde
            : name == PcEmulatorSession.VgaOptionRomFile ? vga : null);
        _owned.Add(session);
        Assert.True(session.SelectProfile(profile));
        session.SetXtIde(true);
        session.PowerCycle();

        bool found = false;
        for (int i = 0; i < 1_500 && !found; i++)
        {
            _ = session.StepFrame();
            found = session.ReadScreenText().Contains("XT-IDE", StringComparison.OrdinalIgnoreCase)
                || session.ReadScreenText().Contains("XTIDE", StringComparison.OrdinalIgnoreCase);
        }

        Assert.True(found, $"The option ROM was not announced. Screen: [{session.ReadScreenText().Trim()}]");
    }

    // T17 stage C, K5 bridge: fitting an expansion edits the configuration, and the configuration alone says what is fitted.
    [Fact]
    public void FittingAnExpansion_EditsTheConfiguration_AndRemovingItTakesItOut()
    {
        PcEmulatorSession session = Session();

        Assert.True(session.SetAdLib(true));
        Assert.True(session.Configuration.Has("adlib"));
        Assert.True(session.HasAdLib);

        Assert.True(session.SetAdLib(false));
        Assert.False(session.Configuration.Has("adlib"));
        Assert.False(session.HasAdLib);
    }

    [Fact]
    public void ADeviceTheConfigurationProvides_DoesNotComeBackAfterItWasRemoved()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.SetAdLib(true));
        string saved = ConfigurationFile.Serialize(session.Configuration);
        Assert.True(session.SetAdLib(false));
        string withoutIt = ConfigurationFile.Serialize(session.Configuration);

        // A restart restores the saved configuration into a new session: only what it holds is fitted.
        PcEmulatorSession restarted = Session();
        Assert.True(restarted.SetConfiguration(ConfigurationFile.Parse(withoutIt)));
        Assert.False(restarted.HasAdLib);
        Assert.True(restarted.SetConfiguration(ConfigurationFile.Parse(saved)));
        Assert.True(restarted.HasAdLib);
        Assert.True(restarted.SetConfiguration(ConfigurationFile.Parse(withoutIt)));
        Assert.False(restarted.HasAdLib); // an old switch is not "or"-ed back in
    }

    [Fact]
    public void TheGamePort_NeedsTheMultiIoCard_WhichAlsoCarriesCom1()
    {
        PcEmulatorSession session = Session();

        Assert.True(session.SetGameJoystick(true));

        Assert.True(session.Configuration.Has("multiio"));
        Assert.True(session.HasGameJoystick);
        Assert.True(session.HasCom1);
        Assert.False(session.SetCom1(false)); // the multi-I/O card cannot lose COM1 on its own
        Assert.True(session.SetGameJoystick(false));
        Assert.False(session.HasGameJoystick);
    }

    [Fact]
    public void TheMouseAndThePrinter_ArePlacedOnTheirPorts()
    {
        PcEmulatorSession session = Session();

        Assert.False(session.SetSerialMouse(true)); // no COM1 yet
        Assert.True(session.SetCom1(true));
        Assert.True(session.SetSerialMouse(true));
        Assert.True(session.SetLptPrinter(true));

        Assert.True(session.HasSerialMouse);
        Assert.True(session.HasLptPrinter);
        Assert.True(session.Configuration.Has("parallel"));
        Assert.True(session.SetCom1(false));
        Assert.False(session.HasSerialMouse); // the mouse was on the card that went
    }

    [Fact]
    public void ACardThatHasNoFreeSlot_IsRefusedWithAReason()
    {
        PcEmulatorSession session = Session();
        MachineConfiguration full = session.Configuration with
        {
            Components = [.. session.Configuration.Components, .. FillerCards.Select((id, index) => new PlacedComponent(id, $"slot{index + 3}"))],
        };
        Assert.True(session.SetConfiguration(full));

        Assert.False(session.SetAdLib(true));
        Assert.Equal("Pc_Unavailable_NoFreeSlot", session.UnavailableKey("adlib", true));
    }

    [Fact]
    public void InsertHardDisk_WhenResetPendingAfterAddingController_ReturnsFalseWithoutThrowing()
    {
        PcEmulatorSession session = Session();
        _ = session.StepFrame();
        Assert.NotNull(session.ActiveConfiguration);

        MachineConfiguration withHdc = PcModuleConfigurations.FindBasic("pc5150-cga")! with
        {
            Components = [.. PcModuleConfigurations.FindBasic("pc5150-cga")!.Components, new PlacedComponent(CardIds.Hdc, "slot3")],
        };
        Assert.True(session.SetConfiguration(withHdc));
        Assert.True(session.HasHardDisk);

        string tempImg = Path.Combine(Path.GetTempPath(), $"wpfapp4-hdd-{Guid.NewGuid():N}.img");
        try
        {
            File.WriteAllBytes(tempImg, new byte[306 * 4 * 17 * 512]);
            Assert.False(session.InsertHardDisk(tempImg, writable: false));
            Assert.Equal(PcEmulatorSession.ErrorNoHardDisk, session.LastError);

            session.Reset();
            Assert.True(session.InsertHardDisk(tempImg, writable: false));
            Assert.Null(session.LastError);
        }
        finally
        {
            session.EjectHardDisk();
            if (File.Exists(tempImg))
            {
                File.Delete(tempImg);
            }
        }
    }

    private static string? FindLocalRom(string relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", relative);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
