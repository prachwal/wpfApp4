namespace Embersail.Core.Memory;

/// <summary>Behaviour of an access to an address that is not mapped to any device.</summary>
public enum UnmappedAccessPolicy
{
    /// <summary>Reads return a configured constant; writes are ignored.</summary>
    ReturnConstant,

    /// <summary>Reads and writes throw a diagnostic exception.</summary>
    Throw,
}
