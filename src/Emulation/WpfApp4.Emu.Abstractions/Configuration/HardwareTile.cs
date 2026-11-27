namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>
/// Wspólna baza kafelka: stan włączenia i typowana konfiguracja zapisywane przez <see cref="IDeviceConfigStore{TConfig}"/>.
/// Kafelek bez schematu (np. 8087) nie ma panelu pod prawym klawiszem.
/// </summary>
public abstract class HardwareTile<TConfig> : IHardwareTile where TConfig : class, IDeviceConfig
{
    private readonly IDeviceConfigStore<TConfig>? _store;
    private readonly ConfigurableTile<TConfig>? _config;
    private bool _enabled;

    protected HardwareTile(string id, string code, string caption, string description, bool defaultEnabled,
        IDeviceConfigSchema<TConfig>? schema = null, IDeviceConfigStore<TConfig>? store = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(caption);
        Id = id;
        Code = code;
        Caption = caption;
        Description = description;
        _store = store;
        if (schema is not null && store is not null)
        {
            _config = new ConfigurableTile<TConfig>(schema, store.Load(schema.Default));
            _config.Changed += OnConfigChanged;
        }
        _enabled = store?.StoredEnabled ?? defaultEnabled;
    }

    public event Action? Changed;

    public string Id { get; }

    public string Code { get; }

    public string Caption { get; }

    public string Description { get; }

    public bool RequiresReset => true;

    public IConfigurableTile? Config => _config;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _store?.SaveEnabled(value);
            Changed?.Invoke();
        }
    }

    public TDevice? ConfigAs<TDevice>() where TDevice : class, IDeviceConfig => _enabled ? _config?.Config as TDevice : null;

    /// <summary>Konfiguracja niezależnie od stanu włączenia (np. do walidacji i podpowiedzi).</summary>
    public TConfig? CurrentConfig => _config?.Config;

    /// <summary>Przywrócenie domyślnych wartości pól (stan włączenia bez zmian).</summary>
    public void ResetConfigToDefault()
    {
        if (_config is null || _store is null) return;
        _config.ResetToDefault();
        _store.Reset(); // po zapisie domyślnych czyścimy zapisane wartości, żeby JSON nie rósł o domyślne
    }

    private void OnConfigChanged()
    {
        if (_config is not null) _store?.Save(_config.Config);
        Changed?.Invoke();
    }
}
