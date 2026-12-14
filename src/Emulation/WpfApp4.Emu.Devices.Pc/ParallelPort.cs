using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

public sealed record ParallelPortState(ushort BasePort, byte Data, byte Control);

/// <summary>
/// Port równoległy drukarki IBM PC (LPT1 = 378h): dane (R/W), status (R) i sterowanie (R/W). Drukarka jest zawsze gotowa (online, z papierem).
/// Opadające zbocze STROBE (bit 0 rejestru sterowania zmienia się z 1 na 0) „drukuje” bajt z zatrzasku danych: <see cref="Printed"/>.
/// Po wydrukowaniu zgłaszane jest IRQ7, jeśli włączono przerwanie (bit 4 sterowania), czyli impuls ACK drukarki.
/// </summary>
public sealed class ParallelPort : IPortMapped
{
    // Status: bit 7 BUSY# = 1 (nie zajęta), bit 6 ACK# = 1, bit 5 PE = 0 (jest papier), bit 4 SELECT = 1, bit 3 ERROR# = 1 (brak błędu).
    public const byte ReadyStatus = 0xD8;
    private readonly Action _raiseIrq;
    private byte _data, _control = 0x0C;

    /// <param name="raiseIrq">Zgłasza IRQ drukarki (ACK); może być pusta akcja.</param>
    /// <param name="basePort">Port bazowy karty (378h = LPT1, 278h = LPT2); urządzenie dekoduje 3 porty od bazy.</param>
    public ParallelPort(Action raiseIrq, ushort basePort = 0x378)
    {
        _raiseIrq = raiseIrq ?? throw new ArgumentNullException(nameof(raiseIrq));
        BasePort = basePort;
    }

    public string Name => "Parallel port";

    public ushort BasePort { get; }

    public ParallelPortState CaptureState() => new(BasePort, _data, _control);

    public static void ValidateState(ParallelPortState state, ushort basePort)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.BasePort != basePort || (state.Control & 0xE0) != 0)
            throw new InvalidDataException("Stan LPT pochodzi z innej konfiguracji portu lub ma nieprawidłowe bity sterujące.");
    }

    public void RestoreState(ParallelPortState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state, BasePort);
        _data = state.Data;
        _control = state.Control;
    }

    public IReadOnlyList<PortRange> Ports => [new(BasePort, (ushort)(BasePort + 2))];

    /// <summary>Bajt przesłany do drukarki; wołane z wątku emulacji.</summary>
    public event Action<byte>? Printed;

    public byte In(ushort port) => (port & 3) switch
    {
        0 => _data,
        1 => ReadyStatus,
        2 => (byte)(_control | 0xE0),
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port & 3)
        {
            case 0: _data = value; break;
            case 2:
            {
                var strobeFell = (_control & 0x01) != 0 && (value & 0x01) == 0;
                _control = (byte)(value & 0x1F);
                if (!strobeFell) break;
                Printed?.Invoke(_data);
                if ((_control & 0x10) != 0) _raiseIrq();
                break;
            }
        }
    }

    public void Advance(long cycles) { }

    public void Reset() { _data = 0; _control = 0x0C; }
}
