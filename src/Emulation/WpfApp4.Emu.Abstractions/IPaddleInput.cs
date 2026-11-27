namespace WpfApp4.Emu.Abstractions;

/// <summary>Stan wejść analogowych i przycisku jednego portu paddli.</summary>
public readonly record struct PaddleState(byte X, byte Y, bool Button)
{
    public static PaddleState Disconnected => new(0xFF, 0xFF, false);
}

/// <summary>Maszyna udostępniająca pary osi paddle wybierane liniami CIA, jak w C64.</summary>
public interface IPaddleInput
{
    void SetPaddle(int port, PaddleState state);

    PaddleState GetPaddle(int port);
}
