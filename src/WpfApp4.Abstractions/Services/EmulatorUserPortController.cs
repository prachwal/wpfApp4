namespace WpfApp4.Services;

public sealed record EmulatorUserPortState(byte Input, byte Output, byte OutputMask, bool Ready);

public interface IEmulatorUserPortController
{
    EmulatorUserPortState? UserPort { get; }
    bool SetUserPortInput(byte value);
    bool StrobeUserPort();
}
