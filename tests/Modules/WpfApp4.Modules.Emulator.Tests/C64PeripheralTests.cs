using System.ComponentModel;
using System.Globalization;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;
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
    public void SecondSid_RefusesSaveStates()
    {
        // The save state holds the CPU, RAM and the first SID only, so a second SID cannot be restored from it.
        using var session = new C64EmulatorSession();
        Assert.True(session.SetSecondSid(0xD500));
        Assert.Throws<InvalidOperationException>(() => session.CaptureSaveState());
    }

    [Fact]
    public void Reu_FitsWithItsSizeAndTakesTheExpansionPort()
    {
        using var session = new C64EmulatorSession();
        Assert.True(session.SetReu(256));
        Assert.Equal(256, session.ReuSizeKb);
        Assert.Equal(256, Assert.IsType<ReuCartridge>(session.InstalledCartridge).SizeKb);
        Assert.False(session.SetRrNetAttached(true));
        Assert.Throws<InvalidOperationException>(() => session.CaptureSaveState());
        Assert.False(session.SetReu(300));
        Assert.True(session.SetReu(null));
        Assert.Null(session.InstalledCartridge);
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
