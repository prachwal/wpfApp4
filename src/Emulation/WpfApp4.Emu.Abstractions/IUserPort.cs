namespace WpfApp4.Emu.Abstractions;

/// <summary>Poziomy elektryczne linii portu użytkownika Commodore.</summary>
public interface IUserPort
{
    /// <summary>Poziom linii PB0–PB7 widziany na złączu.</summary>
    byte PortBPins { get; }

    /// <summary>Poziom linii PA2 widziany na złączu.</summary>
    bool Pa2PinHigh { get; }

    /// <summary>Poziom linii FLAG2 widziany przez układ.</summary>
    bool Flag2PinHigh { get; }

    /// <summary>Poziom linii SP2 widziany na złączu.</summary>
    bool Sp2PinHigh { get; }

    /// <summary>Poziom linii CNT2 widziany na złączu.</summary>
    bool Cnt2PinHigh { get; }

    /// <summary>Zmienia wejściowy poziom linii PB0–PB7.</summary>
    void SetPortBInput(byte levels);

    /// <summary>Zmienia wejściowy poziom linii PA2.</summary>
    void SetPa2Input(bool high);

    /// <summary>Zmienia wejściowy poziom linii FLAG2.</summary>
    void SetFlag2Input(bool high);

    /// <summary>Zmienia wejściowy poziom linii SP2.</summary>
    void SetSp2Input(bool high);

    /// <summary>Zmienia wejściowy poziom linii CNT2.</summary>
    void SetCnt2Input(bool high);

    /// <summary>Zmiana poziomu linii PB0–PB7 na złączu.</summary>
    event Action<byte>? PortBPinsChanged;

    /// <summary>Zmiana poziomu linii PA2 na złączu.</summary>
    event Action<bool>? Pa2PinChanged;
}
