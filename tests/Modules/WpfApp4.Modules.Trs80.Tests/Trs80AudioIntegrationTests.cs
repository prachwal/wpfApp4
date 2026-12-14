using WpfApp4.Modules.Trs80.Services;
using WpfApp4.Emu.Machines.Trs80;
using Xunit;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using static WpfApp4.Modules.Trs80.Tests.Stubs;

namespace WpfApp4.Modules.Trs80.Tests;

public sealed class Trs80AudioIntegrationTests
{
    [Fact]
    public async Task SettingsControlAudioAndDisposalDisablesItsSource()
    {
        StubUserSettingsService settings = new();
        Trs80EmulatorSession session = new(_ => null);
        Trs80ViewModel viewModel = new(session, settings, new StubLocalizationService());
        try
        {
            Assert.True(session.HasAudioStream);
            Assert.Equal(Trs80CassettePort.AudioSampleRate, session.AudioSampleRate);
            Assert.Equal(0, session.ReadAudioSamples(new short[8]));

            await settings.SaveAsync(settings.Current with { AudioMuted = true });
            Assert.False(session.HasAudioStream);

            await settings.SaveAsync(settings.Current with { AudioMuted = false, AudioVolumePercent = 0 });
            Assert.False(session.HasAudioStream);

            await settings.SaveAsync(settings.Current with { AudioMuted = false, AudioVolumePercent = 65 });
            Assert.True(session.HasAudioStream);
        }
        finally
        {
            viewModel.Dispose();
            session.Dispose();
        }

        Assert.False(session.HasAudioStream);
    }
}
