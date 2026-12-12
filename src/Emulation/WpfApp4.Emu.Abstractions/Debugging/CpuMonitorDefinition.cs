namespace WpfApp4.Emu.Abstractions.Debugging;

/// <summary>
/// Dane prezentacji procesora dla monitora CPU: grupy rejestrów, flagi i granica adresowa.
/// Definicję dostarcza rdzeń (lub sesja) i jest renderowana przez generyczny panel monitora.
/// </summary>
public sealed record CpuMonitorDefinition(
    string DisplayName,
    IReadOnlyList<CpuMonitorGroup> Groups,
    IReadOnlyList<CpuMonitorFlag> Flags,
    uint AddressMask)
{
    /// <summary>Rejestr flagowy sterowany przełącznikami flag (np. "F", "P"); null gdy nieedytowalny.</summary>
    public string? FlagsRegister { get; init; }

    /// <summary>Rejestr parowany zawierający flagi w młodszym bajcie (np. "AF"), gdy sesja nie wystawia rejestru flag osobno.</summary>
    public string? FlagsPairRegister { get; init; }
}

/// <summary>Grupa rejestrów renderowana jako jeden blok monitora (np. rejestry główne, rejestry alternatywne).</summary>
public sealed record CpuMonitorGroup(string Title, IReadOnlyList<CpuMonitorRegister> Registers);

/// <summary>Pojedynczy rejestr monitora: nazwa zwracana przez <c>GetRegister</c>/<c>SetRegister</c> i szerokość w bitach.</summary>
public sealed record CpuMonitorRegister(string Name, int Bits);

/// <summary>Pojedyncza flaga w rejestrze flagowym: pozycja bitu, litera wyświetlana i opis (toolTip).</summary>
public sealed record CpuMonitorFlag(int Bit, char Letter, string Description);
