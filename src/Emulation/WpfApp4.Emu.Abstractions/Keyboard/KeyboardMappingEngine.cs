namespace WpfApp4.Emu.Abstractions.Keyboard;

/// <summary>
/// Per-instance, UI-independent keyboard mapping engine driven by a validated <see cref="KeyboardProfile"/>.
/// Tracks held host chords per <c>sourceId</c>, reference-counts guest keys, remembers the exact chord
/// pressed at key-down until key-up, and supports isolated <see cref="ReleaseSource"/> and <see cref="ReleaseAll"/>.
/// </summary>
public sealed class KeyboardMappingEngine
{
    private readonly KeyboardProfile _profile;
    private readonly Dictionary<string, KeyboardBinding> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string SourceId, string HostKey), IReadOnlyList<string>> _activeBySource = [];
    private readonly Dictionary<string, int> _guestRefCounts = new(StringComparer.Ordinal);
    private readonly Action<string, bool>? _onGuestKeyChanged;

    public KeyboardMappingEngine(KeyboardProfile profile, Action<string, bool>? onGuestKeyChanged = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var validation = KeyboardProfileSerializer.Validate(profile);
        if (!validation.IsValid)
            throw new ArgumentException($"Invalid keyboard profile '{profile.MachineId}/{profile.ProfileId}': {string.Join("; ", validation.Errors)}", nameof(profile));

        _profile = profile;
        _onGuestKeyChanged = onGuestKeyChanged;

        foreach (var binding in profile.Bindings)
        {
            _bindings[BuildChordKey(binding.HostKey, binding.Modifiers)] = binding;
        }
    }

    public KeyboardProfile Profile => _profile;

    public bool IsGuestKeyPressed(string guestKeyId) =>
        _guestRefCounts.TryGetValue(guestKeyId, out var count) && count > 0;

    public IReadOnlyCollection<string> GetActiveGuestKeys() =>
        _guestRefCounts.Where(static kv => kv.Value > 0).Select(static kv => kv.Key).ToArray();

    public IReadOnlyCollection<string> GetActiveSources() =>
        _activeBySource.Keys.Select(static k => k.SourceId).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Processes a host key-down or key-up event from <paramref name="sourceId"/>.
    /// Returns true if the event matched a binding or released an active held key.
    /// </summary>
    public bool ProcessKeyEvent(string sourceId, string hostKey, IReadOnlyList<string>? modifiers, bool pressed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostKey);

        var key = (sourceId, hostKey.ToUpperInvariant());
        if (!pressed)
        {
            if (!_activeBySource.Remove(key, out var heldGuests))
                return false;
            DecrementGuests(heldGuests);
            return true;
        }

        // Idempotency: if this exact source+hostKey is already held, do not double-count.
        if (_activeBySource.ContainsKey(key))
            return true;

        var mods = modifiers ?? [];
        if (!_bindings.TryGetValue(BuildChordKey(hostKey, mods), out var binding)
            && (mods.Count == 0 || !_bindings.TryGetValue(BuildChordKey(hostKey, []), out binding)))
        {
            return false;
        }

        _activeBySource[key] = binding.GuestKeys;
        IncrementGuests(binding.GuestKeys);
        return true;
    }

    /// <summary>Releases all guest keys held by one source without affecting other sources.</summary>
    public void ReleaseSource(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        var toRemove = _activeBySource.Keys.Where(k => string.Equals(k.SourceId, sourceId, StringComparison.Ordinal)).ToList();
        foreach (var k in toRemove)
        {
            if (_activeBySource.Remove(k, out var heldGuests))
                DecrementGuests(heldGuests);
        }
    }

    /// <summary>Releases every held key from every source (focus loss, reset, profile switch).</summary>
    public void ReleaseAll()
    {
        if (_activeBySource.Count == 0 && _guestRefCounts.Count == 0)
            return;

        _activeBySource.Clear();
        var active = _guestRefCounts.Where(static kv => kv.Value > 0).Select(static kv => kv.Key).ToList();
        _guestRefCounts.Clear();
        if (_onGuestKeyChanged is { } cb)
        {
            foreach (var g in active)
                cb(g, false);
        }
    }

    private void IncrementGuests(IReadOnlyList<string> guestKeys)
    {
        foreach (var g in guestKeys)
        {
            _guestRefCounts.TryGetValue(g, out var prev);
            var next = prev + 1;
            _guestRefCounts[g] = next;
            if (prev == 0)
                _onGuestKeyChanged?.Invoke(g, true);
        }
    }

    private void DecrementGuests(IReadOnlyList<string> guestKeys)
    {
        foreach (var g in guestKeys)
        {
            if (!_guestRefCounts.TryGetValue(g, out var prev) || prev <= 0)
                continue;
            var next = prev - 1;
            if (next == 0)
            {
                _guestRefCounts.Remove(g);
                _onGuestKeyChanged?.Invoke(g, false);
            }
            else
            {
                _guestRefCounts[g] = next;
            }
        }
    }

    private static string BuildChordKey(string hostKey, IReadOnlyList<string> modifiers)
    {
        if (modifiers.Count == 0)
            return hostKey.ToUpperInvariant();
        var normMods = string.Join("+", modifiers.OrderBy(static m => m, StringComparer.OrdinalIgnoreCase).Select(static m => m.ToUpperInvariant()));
        return $"{hostKey.ToUpperInvariant()}|{normMods}";
    }
}
