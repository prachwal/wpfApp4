namespace WpfApp4.Services;

public interface IAppVersionProvider
{
    string InformationalVersion { get; }

    string FileVersion { get; }
}
