using System.Text.Json.Nodes;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Devices;
using WpfApp4.Services;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64CiaRevisionTests
{
    private static EmulatorViewModel CreateViewModel(C64EmulatorSession session) =>
        new(session, new C64SerialInterfaceTests.StubUserSettingsService(), new C64SerialInterfaceTests.StubLocalizationService(), null, []);

    [Fact]
    public void Contract_DefaultsToTheOldChip_AndSelectingAnotherRebuildsTheMachine()
    {
        using C64EmulatorSession session = new();
        using EmulatorViewModel vm = CreateViewModel(session);
        var cia = (IEmulatorCiaRevision)vm;

        Assert.Equal(["6526", "6526a"], cia.CiaRevisionIds);
        Assert.Equal("6526", cia.SelectedCiaRevisionId);

        Assert.True(cia.SelectCiaRevision("6526A"));

        Assert.Equal(Cia6526Revision.Mos6526A, session.CiaRevision);
        Assert.Equal("6526a", cia.SelectedCiaRevisionId);
        Assert.False(cia.SelectCiaRevision("8520"));
        Assert.Equal(Cia6526Revision.Mos6526A, session.CiaRevision);
    }

    [Fact]
    public void ChoiceSurvivesAnotherRebuild()
    {
        using C64EmulatorSession session = new();
        session.Reconfigure(TvStandard.Pal, session.SidModel, session.DiskMode, ciaRevision: Cia6526Revision.Mos6526A);

        session.Reconfigure(TvStandard.Ntsc, session.SidModel, session.DiskMode);

        Assert.Equal(Cia6526Revision.Mos6526A, session.CiaRevision);
    }

    [Fact]
    public void SaveState_CarriesTheChoice_AndAnOldFileMeansTheOldChip()
    {
        using C64EmulatorSession session = new();
        session.Reconfigure(TvStandard.Pal, session.SidModel, session.DiskMode, ciaRevision: Cia6526Revision.Mos6526A);
        session.StepFrame();
        C64SaveState state = session.CaptureSaveState();
        Assert.Equal(Cia6526Revision.Mos6526A, state.CiaRevision);

        using C64EmulatorSession fresh = new();
        fresh.StepFrame();
        fresh.RestoreSaveState(C64SaveState.Deserialize(state.Serialize()));
        Assert.Equal(Cia6526Revision.Mos6526A, fresh.CiaRevision);

        JsonObject json = JsonNode.Parse(state.Serialize())!.AsObject();
        json.Remove("CiaRevision");
        Assert.Equal(Cia6526Revision.Mos6526, C64SaveState.Deserialize(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString())).CiaRevision);
    }
}
