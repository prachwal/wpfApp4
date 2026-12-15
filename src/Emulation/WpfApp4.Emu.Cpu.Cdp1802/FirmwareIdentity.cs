namespace Embersail.Cdp1802;

/// <summary>ROM identity used to validate a system snapshot.</summary>
public sealed record FirmwareIdentity
{
    /// <summary>Initializes a new instance of the <see cref="FirmwareIdentity"/> class.</summary>
    /// <param name="size">The firmware size in bytes.</param>
    /// <param name="fingerprint">The lowercase SHA-256 fingerprint.</param>
    public FirmwareIdentity(int size, string fingerprint)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        Size = size;
        Fingerprint = fingerprint;
    }

    /// <summary>Gets the firmware size in bytes.</summary>
    public int Size { get; }

    /// <summary>Gets the lowercase SHA-256 fingerprint.</summary>
    public string Fingerprint { get; }
}
