namespace WpfApp4.Emu.Devices.Pc;

/// <summary>Stan myszy szeregowej, w tym niewysłany ruch i czas identyfikacji.</summary>
public sealed record MicrosoftSerialMouseState(ushort UartBasePort, long ClockHz, int X, int Y,
    bool Left, bool Right, bool SentLeft, bool SentRight, bool Powered, long IdentifyCycles, long PacketCycles);
