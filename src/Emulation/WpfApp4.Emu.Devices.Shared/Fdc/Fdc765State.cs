namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>
/// NEC 765 w stanie bezczynności (bez trwającego polecenia): rejestry DOR/silników, kolejka parametrów, wyników i przerwań,
/// cylindry i flagi zmiany dysku. Trwające polecenie ma domknięcie (delegat), więc kontroler zapisuje stan dopiero po zakończeniu.
/// </summary>
public sealed record Fdc765State(
    byte Dor,
    byte Motors,
    byte Command,
    int ExpectedParameters,
    byte[] Parameters,
    byte[] Result,
    byte[][] PendingInterrupts,
    long Clock,
    int DataRateKbps,
    byte[] Cylinders,
    bool[] DiskChanged,
    bool[] EightyTrack,
    long[] LastBusyClock,
    bool[] LastBusyWrite);
