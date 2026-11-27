namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>Adapter <see cref="IDeviceConfigStore{TConfig}"/> na stan kafelków zapisany w profilu użytkownika.</summary>
public sealed class DeviceConfigStore<TConfig>(IHardwareTileState state, string tileId, IDeviceConfigSchema<TConfig> schema)
    : IDeviceConfigStore<TConfig> where TConfig : IDeviceConfig
{
    private readonly IHardwareTileState _state = state ?? throw new ArgumentNullException(nameof(state));
    private readonly string _tileId = string.IsNullOrWhiteSpace(tileId) ? throw new ArgumentException("Brak identyfikatora kafelka.", nameof(tileId)) : tileId;
    private readonly IDeviceConfigSchema<TConfig> _schema = schema ?? throw new ArgumentNullException(nameof(schema));

    public bool? StoredEnabled => _state.GetEnabled(_tileId);

    public void SaveEnabled(bool enabled) => _state.SetEnabled(_tileId, enabled);

    public TConfig Load(TConfig fallback)
    {
        var config = fallback;
        foreach (var (key, value) in _state.GetValues(_tileId))
        {
            if (_schema.Fields.Any(field => string.Equals(field.Key, key, StringComparison.Ordinal)))
                config = _schema.With(config, key, value);
        }
        return config;
    }

    public void Save(TConfig config)
    {
        foreach (var field in _schema.Fields)
            _state.SetValue(_tileId, field.Key, _schema.Get(config, field.Key));
    }

    public void Reset() => _state.ClearValues(_tileId);
}
