using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Cassette;

public enum CassetteMode { Stopped, Playing, Recording, Rewinding }

/// <summary>
/// Magnetofon na złączu DIN 5150. Właściwości to migawki czytane z timera UI; polecenia trafiają do wątku emulacji (jak <see cref="IFloppyDrive"/>).
/// Taśma jedzie w trybie Playing/Recording tylko przy włączonym silniku (REMOTE z portu 61h), Rewinding zawsze.
/// </summary>
public interface ICassetteDeck
{
    /// <summary>The tape file behind the cassette, or null.</summary>
    string? ImagePath { get; }

    string Label { get; }
    bool HasTape { get; }
    string? ImageName { get; }
    bool IsWritable { get; }
    /// <summary>PB3 portu 61h = 0: komputer włączył silnik.</summary>
    bool MotorOn { get; }
    CassetteMode Mode { get; }
    TimeSpan Position { get; }
    TimeSpan Length { get; }

    void Insert(string path, bool writable); // IOException / InvalidDataException / UnauthorizedAccessException / ArgumentException
    void Eject();                            // przy nagrywaniu: Stop + zrzut na dysk
    void Play();
    void Record();                           // InvalidOperationException, gdy !IsWritable
    void Stop();
    void Rewind();                           // do pozycji 0, potem Mode = Stopped
}
