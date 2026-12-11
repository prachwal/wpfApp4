namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Opisuje urządzenie dostępne w przestrzeni adresowej: okno, priorytet i kierunki transferu.</summary>
/// <remarks>
/// Kontrakt rozszerza <see cref="IMemoryBus"/> o metadane potrzebne mapie pamięci do zbudowania
/// wiązania. <see cref="Read"/> i <see cref="Write"/> otrzymują offset wewnątrz okna
/// <see cref="Range"/>, a nie adres widoku CPU — mirrory usuwa mapa.
/// Rozszerzenie istniejącego kontraktu, a nie drugi interfejs odczytu/zapisu, utrzymuje
/// jeden sposób dostępu do pamięci.
/// </remarks>
public interface IMemoryMappedDevice : IMemoryBus
{
    /// <summary>Nazwa urządzenia używana w diagnostyce i komunikatach o niepodłączonym oknie.</summary>
    string Name { get; }

    /// <summary>Okno adresowe, w którym urządzenie odpowiada.</summary>
    AddressRange Range { get; }

    /// <summary>Priorytet rozstrzygający nakładanie się okien; wyższa wartość wygrywa.</summary>
    int Priority { get; }

    /// <summary>Określa, czy urządzenie obsługuje odczyt przez CPU.</summary>
    bool CanRead { get; }

    /// <summary>Określa, czy urządzenie obsługuje zapis przez CPU.</summary>
    bool CanWrite { get; }
}
