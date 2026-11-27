namespace WpfApp4.Services;

public sealed record AudioOutputDeviceInfo(
    string Id,
    int DeviceIndex,
    string Name,
    int Channels,
    bool IsDefault);

public interface IAudioDeviceService
{
    public const string DefaultDeviceId = "default";

    IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices();

    Task PlayTestToneAsync(string? deviceId, int volumePercent, CancellationToken cancellationToken = default);
}
