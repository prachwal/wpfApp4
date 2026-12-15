namespace Embersail.Core.Memory;

/// <summary>Behaviour of a write addressed to read-only memory.</summary>
public enum RomWritePolicy
{
    /// <summary>The write is accepted by the bus and ignored by the device.</summary>
    Ignore,

    /// <summary>The write throws a diagnostic exception.</summary>
    Throw,
}
