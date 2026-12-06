namespace WpfApp4.Services;

public enum AudioOutputChannelMode
{
    Both = 0,
    Left = 1,
    Right = 2
}

public enum AudioInputChannelMode
{
    MonoMix = 0,
    LeftOnly = 1,
    RightOnly = 2
}

public enum AudioInputSource
{
    HostInput = 0,
    OutputLoopback = 1,
    Combined = 2
}

public sealed record AudioOutputDeviceInfo(
    string Id,
    int DeviceIndex,
    string Name,
    int Channels,
    bool IsDefault);

public sealed record AudioInputDeviceInfo(
    string Id,
    int DeviceIndex,
    string Name,
    int Channels,
    bool IsDefault);

public interface IAudioDeviceService
{
    public const string DefaultDeviceId = "default";

    IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices();

    IReadOnlyList<AudioInputDeviceInfo> GetInputDevices() => [];

    Task PlayTestToneAsync(string? deviceId, int volumePercent, CancellationToken cancellationToken = default);

    Task PlayTestToneAsync(
        string? deviceId,
        int volumePercent,
        AudioOutputChannelMode channelMode,
        int sampleRate = 44_100,
        CancellationToken cancellationToken = default) =>
        PlayTestToneAsync(deviceId, volumePercent, cancellationToken);
}
