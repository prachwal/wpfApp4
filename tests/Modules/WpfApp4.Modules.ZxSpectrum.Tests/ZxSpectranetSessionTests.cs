using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>The Spectranet as an expansion of a machine in the application. A blank flash image stands for the firmware.</summary>
public sealed class ZxSpectranetSessionTests
{
    private static ZxSpectrumEmulatorSession Create(string model = "zx48")
    {
        ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(ZxSpectrumModel.FindById(model)!);
        session.SetSpectranetFlash(new byte[ZxSpectranet.FlashLength]);
        session.SetInterface1Rom(new byte[8_192]);
        return session;
    }

    private static ZxSpectrumViewModel ViewModel(ZxSpectrumEmulatorSession session) =>
        new(session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());

    private static EmulatorExpansion Expansion(ZxSpectrumViewModel vm, string id) => Assert.Single(vm.Expansions, e => e.Id == id);

    [ZxModelFact]
    public void Attaching_GivesTheStatus_AndDetachingTakesItAway()
    {
        using ZxSpectrumEmulatorSession session = Create();
        using ZxSpectrumViewModel vm = ViewModel(session);
        Assert.True(Expansion(vm, "spectranet").IsAvailable);
        Assert.Null(((IEmulatorSpectranetStatus)vm).SpectranetStatus);

        Assert.True(vm.SetExpansionAttached("spectranet", true));
        Assert.True(session.EnsureInitialized());

        SpectranetStatus status = Assert.IsType<SpectranetStatus>(((IEmulatorSpectranetStatus)vm).SpectranetStatus);
        Assert.True(status.IsPaged);
        Assert.Equal(["0: closed", "1: closed", "2: closed", "3: closed"], status.Sockets);

        Assert.True(vm.SetExpansionAttached("spectranet", false));
        Assert.Null(((IEmulatorSpectranetStatus)vm).SpectranetStatus);
    }

    [ZxModelFact]
    public void SpectranetAndInterface1_ExcludeEachOther()
    {
        using ZxSpectrumEmulatorSession session = Create();
        using ZxSpectrumViewModel vm = ViewModel(session);

        Assert.True(vm.SetExpansionAttached("spectranet", true));
        Assert.False(Expansion(vm, "interface1").IsAvailable);
        Assert.False(vm.SetExpansionAttached("interface1", true));

        Assert.True(vm.SetExpansionAttached("spectranet", false));
        Assert.True(vm.SetExpansionAttached("interface1", true));
        Assert.False(Expansion(vm, "spectranet").IsAvailable);
        Assert.False(vm.SetExpansionAttached("spectranet", true));
    }

    [ZxModelFact]
    public void SaveStates_AreRefusedWithTheCardFitted()
    {
        using ZxSpectrumEmulatorSession session = Create();
        Assert.True(session.EnsureInitialized());
        ZxSaveState before = session.CaptureSaveState();
        session.IsSpectranetAttached = true;

        ZxException save = Assert.Throws<ZxException>(() => session.CaptureSaveState());
        ZxException load = Assert.Throws<ZxException>(() => session.RestoreSaveState(before));
        Assert.Throws<ZxException>(() => session.LoadStateFromBytes("game.sna", new byte[49_179]));

        Assert.Equal("Zx_ErrorStateSpectranet", save.Error.Key);
        Assert.Equal("Zx_ErrorStateSpectranet", load.Error.Key);
    }

    [ZxModelFact]
    public void TheCard_BelongsToItsCopy_LikeTheNetworkLead()
    {
        using ZxSpectrumEmulatorSession session = Create();
        using ZxSpectrumViewModel vm = ViewModel(session);

        Assert.Contains("spectranet", ((IEmulatorCopyExpansions)vm).CopyExpansionIds);
    }

    [ZxModelFact("zxplus3")]
    public void APlus3_CannotTakeTheCard()
    {
        using ZxSpectrumEmulatorSession session = Create("zxplus3");
        using ZxSpectrumViewModel vm = ViewModel(session);

        Assert.False(Expansion(vm, "spectranet").IsAvailable);
        Assert.False(vm.SetExpansionAttached("spectranet", true));
    }
}
