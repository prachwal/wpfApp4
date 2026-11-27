namespace WpfApp4.Emu.Abstractions;

/// <summary>Kierunki i przycisk ognia joysticka cyfrowego (bit = wciśnięty).</summary>
[Flags]
public enum JoystickButtons : byte
{
    None = 0,
    Up = 1,
    Down = 2,
    Left = 4,
    Right = 8,
    Fire = 16,
}

/// <summary>Maszyna z portem(-ami) joysticka: host ustawia stan portu (1 lub 2), maszyna czyta go przy odczycie układu wejścia (np. CIA1 w C64).</summary>
public interface IJoystickInput
{
    /// <summary>Liczba portów joysticka maszyny.</summary>
    int JoystickPorts { get; }

    void SetJoystick(int port, JoystickButtons buttons);

    JoystickButtons GetJoystick(int port);
}
