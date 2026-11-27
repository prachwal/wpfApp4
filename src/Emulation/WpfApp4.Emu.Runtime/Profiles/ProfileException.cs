namespace WpfApp4.Emu.Runtime.Profiles;

public sealed class ProfileException : InvalidOperationException
{
    public ProfileException(string message) : base(message) { }
    public ProfileException(string message, Exception innerException) : base(message, innerException) { }
}
