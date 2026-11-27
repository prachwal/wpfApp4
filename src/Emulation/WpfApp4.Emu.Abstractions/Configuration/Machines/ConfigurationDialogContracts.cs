namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

// Kontrakt modalnego okna konfiguratora (opis: docs/emulation/machine-configurations.md, sekcja "Modalne okno konfiguratora").

/// <summary>Co otworzyć: id konfiguracji (preset/profil użytkownika) albo ścieżka pliku; oba puste = ostatnio używana lub pierwszy preset.
/// PanelBoardKey/PanelValues – bieżący wybór panelu zakładki Emulatory (podpowiedź „z panelu: …”).</summary>
public sealed record ConfigurationDialogRequest(string? ConfigurationId = null, string? FilePath = null, string? PanelBoardKey = null, IReadOnlyDictionary<string, string>? PanelValues = null);

/// <summary>Wynik okna: <see cref="Saved"/> = zapisano profil/plik; <see cref="Error"/> != null = plik nie dał się otworzyć (okno pokazało komunikat).</summary>
public sealed record ConfigurationDialogResult(bool Saved, string? ConfigurationId = null, string? FilePath = null, string? Error = null)
{
    /// <summary>Kod wyjścia trybu <c>--configure</c>: 0 zapisano, 1 anulowano, 2 błąd pliku.</summary>
    public int ExitCode => Error is not null ? 2 : Saved ? 0 : 1;
}

/// <summary>Jedyny punkt otwierania okna konfiguratora (zakładka Emulatory, <c>--configure</c>, testy z atrapą). Nie uruchamia maszyny.</summary>
public interface IConfigurationDialogService
{
    /// <summary>Otwiera okno modalnie (z właścicielem, gdy podano okno WPF) i zwraca wynik po zamknięciu.</summary>
    ConfigurationDialogResult Show(ConfigurationDialogRequest request, object? owner = null);
}
