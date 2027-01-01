using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>Karty dźwiękowe i port gier w module PC: rozszerzenia, reset przez ExpansionSet, joystick przez MCP, dźwięk i WAV.</summary>
public sealed class PcSoundCardsModuleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-sound").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly PcEmulatorSession _session;
    private readonly PcViewModel _vm;

    public PcSoundCardsModuleTests()
    {
        string bios = Path.Combine(_folder, "bios.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        _session = new PcEmulatorSession(name => name == PcEmulatorSession.BiosFile ? bios : null);
        _vm = new PcViewModel(_session, _settings, new StubLocalizationService(), profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void SoundBlaster_AttachedThroughTheExpansion_RefusesAdLibAsItsOwnOplIsAlreadyThere()
    {
        Assert.True(_vm.SetExpansionAttached("sb", true));
        Assert.True(_vm.HasSoundBlaster);

        Assert.False(_vm.SetExpansionAttached("adlib", true));
        Assert.False(_vm.HasAdLib);
        Assert.False(_vm.Expansions.Single(e => e.Id == "adlib").IsAvailable);
    }

    [Fact]
    public void AdLibFittedFirst_RefusesSoundBlasterAndKeepsAdLib()
    {
        Assert.True(_vm.SetExpansionAttached("adlib", true));

        Assert.False(_vm.SetExpansionAttached("sb", true));
        Assert.False(_vm.HasSoundBlaster);
        Assert.True(_vm.HasAdLib);
        Assert.Equal("Pc_SbAdLibConflict", _vm.Expansions.Single(e => e.Id == "sb").UnavailableReason);
    }

    [Fact]
    public void AdLib_AttachesWhenNoSoundBlasterIsFitted()
    {
        Assert.True(_vm.SetExpansionAttached("adlib", true));

        Assert.True(_vm.HasAdLib);
        Assert.True(_vm.Expansions.Single(e => e.Id == "adlib").IsAttached);
    }

    [Fact]
    public void Covox_AttachesAndDetachesThroughTheExpansion()
    {
        Assert.True(_vm.SetExpansionAttached("parallel-covox", true));
        Assert.True(_vm.HasCovox);

        Assert.True(_vm.SetExpansionAttached("parallel-covox", false));
        Assert.False(_vm.HasCovox);
    }

    [Fact]
    public void GameJoystick_ExposesPortOneOnlyWhileTheGamePortIsFitted()
    {
        Assert.Empty(_vm.JoystickPorts);
        Assert.NotNull(_vm.JoystickUnavailableReason);

        Assert.True(_vm.SetExpansionAttached("game-joystick", true));

        Assert.Equal([1], _vm.JoystickPorts);
        Assert.Null(_vm.JoystickUnavailableReason);
        Assert.False(_vm.SetJoystick(2, false, false, false, false, true));
        Assert.True(_vm.SetJoystick(1, false, false, false, false, true));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Fire, _session.Joystick);
    }

    [Fact]
    public void GameJoystick_HeldStateSurvivesAMachineRebuild()
    {
        Assert.True(_vm.SetExpansionAttached("game-joystick", true));
        Assert.True(_vm.SetJoystick(1, false, false, true, false, false));

        _session.PowerCycle();

        Assert.Equal(JoystickButtons.Left, _session.Joystick);
    }

    [Fact]
    public void Joystick_DetachingTheGamePortReleasesTheButtons()
    {
        Assert.True(_vm.SetExpansionAttached("game-joystick", true));
        Assert.True(_vm.SetJoystick(1, true, false, false, false, true));

        Assert.True(_vm.SetExpansionAttached("game-joystick", false));

        Assert.Equal(JoystickButtons.None, _session.Joystick);
    }

    [Fact]
    public void Audio_WithoutAMachineIsSilentAndAtTheCatalogRate()
    {
        var samples = new short[256];
        samples.AsSpan().Fill(1234);

        Assert.Equal(0, _session.ReadAudioSamples(samples));
        Assert.All(samples, sample => Assert.Equal(0, sample));
        Assert.Equal(44_100, PcEmulatorSession.AudioSampleRate);
    }

    [Fact]
    public async Task AudioRead_DoesNotWaitForMachineBuildLock()
    {
        using var machineBuildStarted = new ManualResetEventSlim();
        using var continueMachineBuild = new ManualResetEventSlim();
        using var session = new PcEmulatorSession(_ =>
        {
            machineBuildStarted.Set();
            continueMachineBuild.Wait();
            return null;
        });
        Task<bool> build = Task.Run(session.StepFrame);

        try
        {
            Assert.True(machineBuildStarted.Wait(TimeSpan.FromSeconds(5)));
            Task<int> read = Task.Run(() => session.ReadAudioSamples(new short[256]));

            Assert.True(await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(1))) == read);
            Assert.Equal(0, await read);
        }
        finally
        {
            continueMachineBuild.Set();
            Assert.True(await Task.WhenAny(build, Task.Delay(TimeSpan.FromSeconds(5))) == build);
        }
    }

    [Fact]
    public void Audio_WavRecordingWritesTheSoundOfTheMachine()
    {
        string path = Path.Combine(_folder, "pc.wav");
        _session.StepFrame(); // builds the machine: without one there is no sound to record

        _session.StartWavRecording(path);
        Assert.True(_session.IsRecordingWav);
        var samples = new short[512];
        _session.ReadAudioSamples(samples);
        string? stopped = _session.StopWavRecording();

        Assert.False(_session.IsRecordingWav);
        Assert.Equal(path, stopped);
        Assert.True(new FileInfo(path).Length > 44, "a WAV file has a 44-byte header and then the samples");
    }

    [Fact]
    public void SoundBlaster_InputSourceSurvivesMachineRebuild()
    {
        Assert.True(_vm.SetExpansionAttached("sb", true));
        _session.SetSoundBlasterInputSource(SoundBlasterInputSource.OutputLoopback);
        _session.PowerCycle();
        _session.StepFrame();

        Assert.Equal(SoundBlasterInputSource.OutputLoopback, _session.ActiveSoundBlasterInputSource);
    }

    [Fact]
    public void HostGamepad_DrivesGamePortWhenFittedAndPreservesRemoteJoystick()
    {
        string bios = Path.Combine(_folder, "bios-gp.rom");
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(PcEmulatorSessionTests.WriteHello));
        StubUserSettingsService settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["pc"] = [new GamepadPortAssignment(1, 2)]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[2] = new GamepadState(true, 2, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios : null);
        using PcViewModel vm = new(session, settings, new StubLocalizationService(),
            profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-gp-media.json")),
            gamepadInputService: gamepad);
        _ = vm.Start();

        Assert.True(vm.SetExpansionAttached("game-joystick", true));
        Assert.True(vm.SetJoystick(1, up: false, down: false, left: false, right: false, fire: true));
        _ = session.StepFrame();

        Assert.Equal(JoystickButtons.Right | JoystickButtons.Fire, session.GetEffectiveJoystick());
    }

    private sealed class FakeGamepad : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state : new(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Keys];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }
}
