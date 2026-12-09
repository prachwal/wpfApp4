using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Behaviors;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Macintosh;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.Macintosh;
using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh.Tests;

public sealed class MacintoshModuleTests
{
    [Fact]
    public void ModuleRegistersScopedRuntimeControllerAndSessionRestoresSnapshot()
    {
        StubLocalization localization = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService>(localization);
        new MacintoshModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        MacintoshEmulatorSession session = scope.ServiceProvider.GetRequiredService<MacintoshEmulatorSession>();

        Assert.Equal("macintosh", controller.MachineId);
        Assert.Equal("Motorola 68000", ((MacintoshViewModel)controller).CpuArchitecture);
        Assert.IsAssignableFrom<IHostMouseSink>(controller);
        Assert.IsAssignableFrom<IEmulatorSerialHost>(controller);
        Assert.True(((IEmulatorSerialHost)controller).SerialController.IsSerialAvailable);
        Assert.Same(scope.ServiceProvider.GetRequiredService<MacintoshViewModel>(), controller);
        Assert.Equal(3, session.Profiles.Count);
        byte[] state = session.SaveState();
        session.Reset();
        session.LoadState(state);
        Assert.Equal("mac-128k", session.SelectedProfileId);
    }

    [Fact]
    public void HasRomCachesProbeUntilProfileChangeOrPowerCycle()
    {
        int calls = 0;
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => { calls++; return null; });
        Assert.Equal(1, calls);
        Assert.False(session.HasRom);
        Assert.False(session.HasRom);
        Assert.Equal(1, calls);
        Assert.True(session.SelectProfile("mac-plus"));
        Assert.False(session.HasRom);
        Assert.Equal(2, calls);
        session.PowerCycle();
        Assert.Equal(3, calls);
    }

    [Fact]
    public void TypeTextQueuesSupportedKeyboardCharactersAndRejectsUnsupportedOnes()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.True(session.TypeText("aA0\r"));
        Assert.False(session.TypeText("a🙂"));
    }

    [Fact]
    public void MouseInputIsAcceptedWithoutRom()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.False(session.HasRom);
        Assert.True(session.SetMouse(4, -3, leftButton: true));
    }

    [Fact]
    public void SerialPanelRoutesChannelATransmitAndQueuesReceiveUntilSccCanAcceptIt()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        StubSerialFactory factory = new();
        SerialLink link = new([factory]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("stub"));
        Assert.False(session.StepFrame());
        Assert.Equal(SerialRoute.Bytes, link.Route);

        Scc8530 scc = session.Machine.Scc;
        WriteRegister(scc, 0, 5, 0x08);
        scc.WriteData(0, 0x41);
        Assert.Equal(new byte[] { 0x41 }, link.AttachedPeripheral<StubSerialPeripheral>()!.Received);

        WriteRegister(scc, 0, 3, 0x01);
        factory.Peripheral!.QueueInput((byte)'B', (byte)'C');
        Assert.False(session.StepFrame());
        Assert.False(scc.CanReceive(0)); // The queued byte was delivered at the frame boundary.
        Assert.Equal((byte)'B', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
        Assert.True(scc.CanReceive(0));
        Assert.False(session.StepFrame());
        Assert.Equal((byte)'C', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
    }

    private static void WriteRegister(Scc8530 scc, int channel, byte register, byte value)
    {
        scc.WriteControl(channel, register);
        scc.WriteControl(channel, value);
    }

    private sealed class StubSerialFactory : ISerialPeripheralFactory
    {
        public string Id => "stub";
        public string NameKey => "stub";
        public StubSerialPeripheral? Peripheral { get; private set; }
        public ISerialPeripheral Create() => Peripheral = new StubSerialPeripheral();
    }

    private sealed class StubSerialPeripheral : ISerialPeripheral, ISerialTextInput
    {
        public List<byte> Received { get; } = [];
        private readonly Queue<byte> _input = new();
        public string Status => "ready";
        public void Receive(byte value) => Received.Add(value);
        public void QueueInput(params byte[] values) { foreach (byte value in values) _input.Enqueue(value); }
        public bool TryRead(out byte value) => _input.TryDequeue(out value);
        public bool Send(string text) => false;
        public void Dispose() { }
    }

    [Fact]
    public void SessionAudioSourceAndWavUseMacintoshSampleRate()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.True(((IAudioStreamAvailability)session).HasAudioStream);
        Assert.Equal(22_254, session.SampleRate);
        string path = Path.Combine(Path.GetTempPath(), $"mac-audio-{Guid.NewGuid():N}.wav");
        try
        {
            session.StartWavRecording(path);
            Assert.True(session.IsRecordingWav);
            Assert.False(session.HasRom);
            Assert.False(session.StepFrame());
            Span<short> samples = stackalloc short[MacVideoAudio.SamplesPerFrame];
            Assert.Equal(370, session.ReadSamples(samples));
            Assert.Equal(path, session.StopWavRecording());
            byte[] wav = File.ReadAllBytes(path);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
            Assert.Equal(22_254, BitConverter.ToInt32(wav, 24));
            Assert.Equal(740, BitConverter.ToInt32(wav, 40));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key switch
        {
            "Macintosh_Profile_128K" => "Macintosh 128K",
            "Macintosh_Profile_512K" => "Macintosh 512K",
            "Macintosh_Profile_Plus" => "Macintosh Plus",
            _ => key
        };
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
