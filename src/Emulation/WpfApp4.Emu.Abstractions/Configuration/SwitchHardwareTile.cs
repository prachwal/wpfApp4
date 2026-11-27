namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>Kafelek bez konfiguracji (np. 8087): zapamiętuje tylko stan włączenia.</summary>
public abstract class SwitchHardwareTile : IHardwareTile
{
    private readonly IHardwareTileState? _state;
    private bool _enabled;

    protected SwitchHardwareTile(IHardwareTileState? state, string id, string code, string caption, string description, bool defaultEnabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Code = code;
        Caption = caption;
        Description = description;
        _state = state;
        _enabled = state?.GetEnabled(id) ?? defaultEnabled;
    }

    public event Action? Changed;

    public string Id { get; }

    public string Code { get; }

    public string Caption { get; }

    public string Description { get; }

    public bool RequiresReset => true;

    public IConfigurableTile? Config => null;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _state?.SetEnabled(Id, value);
            Changed?.Invoke();
        }
    }

    public TDevice? ConfigAs<TDevice>() where TDevice : class, IDeviceConfig => null;

    public void ResetConfigToDefault() { }
}
