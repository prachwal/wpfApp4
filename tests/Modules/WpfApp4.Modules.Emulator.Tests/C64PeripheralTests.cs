using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64PeripheralTests
{
    [Fact]
    public void SecondSid_MovesBetweenDecodedAddressesAndRefusesOthers()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetSecondSid(0xD420));
        Assert.Equal((ushort)0xD420, session.SecondSidAddress);
        Assert.True(session.SetSecondSid(0xDE00));
        Assert.Equal((ushort)0xDE00, session.SecondSidAddress);
        Assert.False(session.SetSecondSid(0x1234));
        Assert.Equal((ushort)0xDE00, session.SecondSidAddress);
        Assert.True(session.SetSecondSid(null));
        Assert.Null(session.SecondSidAddress);
    }

    [Fact]
    public void SecondSid_RoundTripsThroughSaveState()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetSecondSid(0xD500));
        session.WithExpansionPort(port =>
        {
            var bus = Assert.IsAssignableFrom<IBus>(port);
            bus.Write(0xD500, 0x34);
            bus.Write(0xD501, 0x12);
            bus.Write(0xD518, 0x0F);
            bus.Write(0xD504, 0x21);
        });
        session.StepFrame();

        C64SaveState captured = session.CaptureSaveState();
        Assert.Equal((ushort)0xD500, captured.SecondSidAddress);
        Assert.NotNull(captured.SecondSid);
        byte[] serialized = captured.Serialize();

        using var restored = new C64EmulatorSession();
        Assert.True(restored.SetSecondSid(0xD420));
        restored.RestoreSaveState(C64SaveState.Deserialize(serialized));

        Assert.Equal((ushort)0xD500, restored.SecondSidAddress);
        C64SaveState after = restored.CaptureSaveState();
        Assert.NotNull(after.SecondSid);
        Assert.Equal(captured.SecondSid!.Registers, after.SecondSid!.Registers);

        // Restoring a save state without a second SID removes the fitted second SID.
        using var plain = new C64EmulatorSession();
        plain.StepFrame();
        restored.RestoreSaveState(C64SaveState.Deserialize(plain.CaptureSaveState().Serialize()));
        Assert.Null(restored.SecondSidAddress);
        Assert.Null(restored.CaptureSaveState().SecondSid);
    }

    [Fact]
    public void Reu_FitsWithItsSizeAndTakesTheExpansionPort()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetReu(256));
        Assert.Equal(256, session.ReuSizeKb);
        Assert.Equal(256, Assert.IsType<ReuCartridge>(session.InstalledCartridge).SizeKb);
        Assert.False(session.SetRrNetAttached(true));
        Assert.False(session.SetReu(300));
        Assert.True(session.SetReu(null));
        Assert.Null(session.InstalledCartridge);
    }

    [Fact]
    public void Reu_RoundTripsThroughSaveState_WithRegistersAndMemory()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetReu(256));
        Assert.True(session.SetSecondSid(0xDE00));
        session.WithExpansionPort(port =>
        {
            var bus = Assert.IsAssignableFrom<IBus>(port);
            for (var i = 0; i < 16; i++) bus.Write((uint)(0x2000 + i), (byte)(0x80 + i));
            bus.Write(0xDF02, 0x00); bus.Write(0xDF03, 0x20);
            bus.Write(0xDF04, 0x50); bus.Write(0xDF05, 0x03);
            bus.Write(0xDF06, 0x02);
            bus.Write(0xDF07, 16); bus.Write(0xDF08, 0x00);
            bus.Write(0xDF01, 0x90); // stash to REU bank 2 $0350
            bus.Write(0xDF09, 0xC0);
            bus.Write(0xDF0A, 0x40);
            bus.Write(0xDE04, 0x41);
        });
        session.StepFrame();

        C64SaveState captured = session.CaptureSaveState();
        Assert.NotNull(captured.Reu);
        Assert.Equal(256, captured.Reu!.SizeKb);
        byte[] serialized = captured.Serialize();

        using var restored = new C64EmulatorSession();
        restored.RestoreSaveState(C64SaveState.Deserialize(serialized));

        Assert.Equal(256, restored.ReuSizeKb);
        Assert.Equal((ushort)0xDE00, restored.SecondSidAddress);
        ReuCartridge restoredReu = Assert.IsType<ReuCartridge>(restored.InstalledCartridge);
        Assert.Equal((byte)0x80, restoredReu.Memory[(2 << 16) + 0x0350]);
        Assert.Equal((byte)0x8F, restoredReu.Memory[(2 << 16) + 0x035F]);
        Assert.Equal(captured.Reu.Mask, restoredReu.CaptureState().Mask);
        Assert.Equal(captured.Reu.Control, restoredReu.CaptureState().Control);
        Assert.Equal(captured.Reu.C64Address, restoredReu.CaptureState().C64Address);
        Assert.Equal(captured.Reu.ReuAddress, restoredReu.CaptureState().ReuAddress);
        Assert.Equal(captured.Reu.Bank, restoredReu.CaptureState().Bank);

        // Restoring a save state without REU detaches the fitted REU.
        using var plain = new C64EmulatorSession();
        plain.StepFrame();
        restored.RestoreSaveState(C64SaveState.Deserialize(plain.CaptureSaveState().Serialize()));
        Assert.Null(restored.ReuSizeKb);
        Assert.Null(restored.InstalledCartridge);
    }

    [Fact]
    public void SaveState_OldFormatWithoutSecondSidOrReu_DeserializesWithNullExpansions()
    {
        using var session = new C64EmulatorSession();
        session.StepFrame();
        JsonObject json = JsonNode.Parse(session.CaptureSaveState().Serialize())!.AsObject();
        json.Remove("SecondSidAddress");
        json.Remove("SecondSid");
        json.Remove("Reu");

        C64SaveState deserialized = C64SaveState.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString()));

        Assert.Null(deserialized.SecondSidAddress);
        Assert.Null(deserialized.SecondSid);
        Assert.Null(deserialized.Reu);
    }

    [Fact]
    public void EmulatorViewModel_QuickSaveAndQuickLoad_WorkWithReuAndSecondSid()
    {
        using var session = new C64EmulatorSession();
        using var vm = new EmulatorViewModel(
            session,
            new C64SerialInterfaceTests.StubUserSettingsService(),
            new C64SerialInterfaceTests.StubLocalizationService());
        Assert.True(vm.SetExpansionAttached("reu-256", true));
        Assert.True(vm.SetExpansionAttached("sid2-d500", true));
        session.StepFrame();

        IEmulatorStateController stateController = vm;
        IEmulatorStateRefusal refusal = vm;
        Assert.True(stateController.QuickSave());
        Assert.Null(refusal.LastStateRefusal);

        long savedCycles = session.TotalCycles;
        session.StepFrame();
        Assert.True(session.TotalCycles > savedCycles);

        Assert.True(stateController.QuickLoad());
        Assert.Null(refusal.LastStateRefusal);
        Assert.Equal(savedCycles, session.TotalCycles);
        Assert.Equal(256, session.ReuSizeKb);
        Assert.Equal((ushort)0xD500, session.SecondSidAddress);
    }

    [Fact]
    public void Reu_ConflictsWithSwiftLinkOnTheExpansionPort()
    {
        using var session = new C64EmulatorSession();
        session.Reconfigure(TvStandard.Pal, session.SidModel, session.DiskMode, serialInterface: C64SerialInterface.SwiftLinkDe);
        Assert.False(session.ExpansionPortFree);
        Assert.False(session.SetReu(128));

        using var withReu = new C64EmulatorSession();
        Assert.True(withReu.SetReu(128));
        Assert.Throws<InvalidOperationException>(() => withReu.Reconfigure(
            TvStandard.Pal, withReu.SidModel, withReu.DiskMode, serialInterface: C64SerialInterface.SwiftLinkDe));
        Assert.Equal(128, withReu.ReuSizeKb);
    }

    [Fact]
    public void Pointers_MouseAndLightPenExcludeEachOtherAndRefuseWhenNotFitted()
    {
        using var session = new C64EmulatorSession();
        Assert.False(session.MoveMouse(1, 1, leftButton: false));
        Assert.False(session.SetLightPen(0, 0, pressed: true));

        Assert.True(session.SetMouseAttached(true));
        Assert.True(session.MoveMouse(3, -2, leftButton: true));
        Assert.False(session.SetLightPenAttached(true));
        Assert.True(session.SetMouseAttached(false));

        Assert.True(session.SetLightPenAttached(true));
        Assert.True(session.SetLightPen(100, 50, pressed: true));
        Assert.True(session.SetLightPen(100, 50, pressed: false));
        Assert.False(session.SetMouseAttached(true));
    }

    [Fact]
    public void Expansions_SecondSidAndReuAreOneChoicePerGroup()
    {
        using var session = new C64EmulatorSession();
        int changes = 0;
        var set = new ExpansionSet<C64EmulatorSession>(session, C64Expansions.All, new StubLocalization(), () => changes++);

        Assert.True(set.SetAttached("sid2-d420", true));
        Assert.True(set.SetAttached("sid2-d500", true));
        Assert.Equal((ushort)0xD500, session.SecondSidAddress);
        Assert.False(set.Expansions.Single(e => e.Id == "sid2-d420").IsAttached);
        Assert.True(set.Expansions.Single(e => e.Id == "sid2-d500").IsAttached);
        Assert.True(set.SetAttached("sid2-d420", false));
        Assert.Equal((ushort)0xD500, session.SecondSidAddress);

        Assert.True(set.SetAttached("reu-128", true));
        Assert.True(set.SetAttached("reu-512", true));
        Assert.Equal(512, session.ReuSizeKb);
        Assert.Equal(5, changes);

        Assert.True(set.SetAttached("reu-512", false));
        Assert.Null(session.ReuSizeKb);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void Expansions_CatalogIdsAreUnique()
    {
        Assert.Equal(C64Expansions.All.Count, C64Expansions.All.Select(d => d.Info.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
