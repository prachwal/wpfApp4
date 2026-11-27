using System.Diagnostics.CodeAnalysis;

namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>Niemutowalny rekord z ustawieniami jednego urządzenia (SoundBlasterConfig, SerialPortConfig, ...).</summary>
public interface IDeviceConfig;

/// <summary>Rodzaj pola konfiguracji; po nim GUI wybiera kontrolkę (ComboBox, CheckBox, TextBox).</summary>
public enum ConfigFieldKind
{
    Bool,
    Choice,
    Port,
    Irq,
    Dma,
    [SuppressMessage("Naming", "CA1720", Justification = "Nazwa odpowiada rodzajowi pola konfiguracji (liczba całkowita), a nie typowi .NET.")]
    Int
}

/// <summary>Jedna dozwolona wartość pola (np. port 220h albo IRQ 7).</summary>
public sealed record ConfigChoice(int Value, string Label);

/// <summary>Opis jednego pola konfiguracji; GUI nie zna typów konfiguracji, zna tylko ten opis.</summary>
public sealed record ConfigField(string Key, string Label, ConfigFieldKind Kind, IReadOnlyList<ConfigChoice> Choices, string? Hint = null);

/// <summary>Schemat jednego typu konfiguracji: wartości domyślne, pola, odczyt/zapis pola i zajęte zasoby.</summary>
public interface IDeviceConfigSchema<TConfig> where TConfig : IDeviceConfig
{
    TConfig Default { get; }

    IReadOnlyList<ConfigField> Fields { get; }

    int Get(TConfig config, string key);

    /// <summary>Zwraca nowy rekord z podmienioną wartością (bez mutacji).</summary>
    TConfig With(TConfig config, string key, int value);

    /// <summary>Jakie porty/IRQ/DMA zajmuje konfiguracja.</summary>
    IReadOnlyList<ResourceClaim> Claims(TConfig config);
}

/// <summary>Rodzaj zasobu komputera, o który konkurują karty.</summary>
public enum ResourceKind
{
    PortRange,
    Irq,
    Dma,
    Memory
}

/// <summary>Roszczenie urządzenia do zasobu; <paramref name="Owner"/> to nazwa kafelka (np. "sb").</summary>
public sealed record ResourceClaim(string Owner, ResourceKind Kind, int Start, int Length = 1)
{
    public int End => Kind is ResourceKind.PortRange or ResourceKind.Memory ? Start + Length - 1 : Start;

    public bool CollidesWith(ResourceClaim other) => Kind == other.Kind && (Kind is not (ResourceKind.PortRange or ResourceKind.Memory)
        ? Start == other.Start
        : Start <= other.End && other.Start <= End);
}

public sealed record ResourceConflict(ResourceClaim A, ResourceClaim B);

/// <summary>Wykrywanie konfliktów między kafelkami (to samo IRQ, nakładające się porty, ten sam kanał DMA).</summary>
public interface IResourceArbiter
{
    IReadOnlyList<ResourceConflict> Check(IEnumerable<ResourceClaim> claims);
}

/// <summary>Nietypowany widok typowanej konfiguracji - to konsumuje generyczny panel pod prawym klawiszem.</summary>
public interface IConfigurableTile
{
    IReadOnlyList<ConfigField> Fields { get; }

    /// <summary>Wiersze panelu (pole + bieżąca wartość), gotowe do bindowania.</summary>
    IReadOnlyList<ConfigFieldRow> Rows { get; }

    int Get(string key);

    void Set(string key, int value);

    void ResetToDefault();

    IReadOnlyList<ResourceClaim> Claims { get; }

    /// <summary>Zmiana wartości pola (GUI odświeża listę konfliktów i pasek resetu).</summary>
    event Action? Changed;
}

/// <summary>Kafelek sprzętu widoczny na zakładce Emulatory.</summary>
public interface IHardwareTile
{
    /// <summary>Klucz w JSON-ie i w /emu/config, np. "sb", "covox", "com1".</summary>
    string Id { get; }

    /// <summary>Krótki kod na kafelku, np. "SB".</summary>
    string Code { get; }

    string Caption { get; }

    /// <summary>Podpowiedź (ToolTip) opisująca urządzenie i jego zasoby.</summary>
    string Description { get; }

    bool Enabled { get; set; }

    bool RequiresReset { get; }

    /// <summary>null = kafelek bez ustawień (np. 8087) - prawy klawisz nic nie pokazuje.</summary>
    IConfigurableTile? Config { get; }

    /// <summary>Bieżąca konfiguracja, gdy kafelek jest włączony; null, gdy karta nie jest w komputerze.</summary>
    TDevice? ConfigAs<TDevice>() where TDevice : class, IDeviceConfig;

    /// <summary>Przywrócenie domyślnych wartości pól (stan włączenia bez zmian).</summary>
    void ResetConfigToDefault();

    /// <summary>Zmiana stanu kafelka albo jego konfiguracji.</summary>
    event Action? Changed;
}

/// <summary>Stan kafelków zapisany w profilu użytkownika (JSON pod kluczem kafelka).</summary>
public interface IHardwareTileState
{
    bool? GetEnabled(string tileId);

    void SetEnabled(string tileId, bool enabled);

    IReadOnlyDictionary<string, int> GetValues(string tileId);

    void SetValue(string tileId, string key, int value);

    void ClearValues(string tileId);
}

/// <summary>Odczyt i zapis konfiguracji jednego kafelka (adapter na <see cref="IHardwareTileState"/>).</summary>
public interface IDeviceConfigStore<TConfig> where TConfig : IDeviceConfig
{
    bool? StoredEnabled { get; }

    void SaveEnabled(bool enabled);

    /// <summary>Konfiguracja z zapisanymi wartościami nałożonymi na <paramref name="fallback"/>.</summary>
    TConfig Load(TConfig fallback);

    void Save(TConfig config);

    void Reset();
}
