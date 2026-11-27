namespace WpfApp4.Emu.Machines.C64.Cycle;

public sealed record C64CycleBusState(
    int Version, byte[] Ram, byte[] ColorRam, byte PortDirection, byte PortData,
    byte BorderColor, byte BackgroundColor, int JoystickState, int PaddlePort1, int PaddlePort2,
    int LightPenButton, bool ResetRequested)
{
    public const int CurrentVersion = 1;
}
