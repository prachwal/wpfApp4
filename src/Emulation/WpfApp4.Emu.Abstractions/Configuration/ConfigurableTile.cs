using System.ComponentModel;
using System.Globalization;

namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>Jedno pole panelu konfiguracji: opis z schematu plus bieżąca wartość czytana i zapisywana przez właściciela.</summary>
public sealed class ConfigFieldRow : INotifyPropertyChanged
{
    private readonly IConfigurableTile _owner;

    internal ConfigFieldRow(IConfigurableTile owner, ConfigField field)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Field = field ?? throw new ArgumentNullException(nameof(field));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ConfigField Field { get; }

    public string Key => Field.Key;

    public string Label => Field.Label;

    public string? Hint => Field.Hint;

    public ConfigFieldKind Kind => Field.Kind;

    public IReadOnlyList<ConfigChoice> Choices => Field.Choices;

    public bool IsToggle => Kind == ConfigFieldKind.Bool;

    public bool IsNumeric => Kind == ConfigFieldKind.Int;

    /// <summary>Porty pokazujemy w hex (220h), pozostałe wartości dziesiętnie.</summary>
    public string TextValue
    {
        get => Kind == ConfigFieldKind.Port
            ? $"{Value:X}h"
            : Value.ToString(CultureInfo.InvariantCulture);
        set
        {
            var text = value?.Trim() ?? string.Empty;
            if (text.Length == 0) return;
            var isHex = text.EndsWith('h') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (isHex) text = text.TrimEnd('h', 'H');
            if (!int.TryParse(isHex ? text[2..] : text, isHex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return;
            Value = parsed;
        }
    }

    public int Value
    {
        get => _owner.Get(Key);
        set
        {
            if (value == _owner.Get(Key)) return;
            _owner.Set(Key, value);
        }
    }

    public bool BoolValue
    {
        get => Value != 0;
        set => Value = value ? 1 : 0;
    }

    /// <summary>Odświeżenie po zmianie wykonanej poza wierszem (reset do domyślnych, zmiana innego pola).</summary>
    internal void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BoolValue)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TextValue)));
    }
}

/// <summary>Jedna, generyczna implementacja typowanej konfiguracji; konkretny kafelek podaje tylko schemat.</summary>
public sealed class ConfigurableTile<TConfig> : IConfigurableTile where TConfig : IDeviceConfig
{
    private readonly IDeviceConfigSchema<TConfig> _schema;
    private readonly List<ConfigFieldRow> _rows;

    public ConfigurableTile(IDeviceConfigSchema<TConfig> schema, TConfig initial)
    {
        _schema = schema ?? throw new ArgumentNullException(nameof(schema));
        Config = initial ?? throw new ArgumentNullException(nameof(initial));
        _rows = schema.Fields.Select(field => new ConfigFieldRow(this, field)).ToList();
    }

    public event Action? Changed;

    public TConfig Config { get; private set; }

    public IReadOnlyList<ConfigField> Fields => _schema.Fields;

    public IReadOnlyList<ConfigFieldRow> Rows => _rows;

    public IReadOnlyList<ResourceClaim> Claims => _schema.Claims(Config);

    public int Get(string key) => _schema.Get(Config, key);

    public void Set(string key, int value)
    {
        var next = _schema.With(Config, key, value);
        if (Equals(next, Config)) return;
        Config = next;
        RefreshRows();
        Changed?.Invoke();
    }

    public void ResetToDefault()
    {
        if (Equals(Config, _schema.Default)) return;
        Config = _schema.Default;
        RefreshRows();
        Changed?.Invoke();
    }

    private void RefreshRows()
    {
        foreach (var row in _rows) row.Refresh();
    }
}
