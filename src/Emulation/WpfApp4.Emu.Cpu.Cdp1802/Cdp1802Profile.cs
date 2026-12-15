using Embersail.Core;

namespace Embersail.Cdp1802;

/// <summary>Timing and identification profile of a CDP1802 configuration.</summary>
public sealed class Cdp1802Profile
{
    /// <summary>Initializes a new instance of the <see cref="Cdp1802Profile"/> class.</summary>
    /// <param name="name">The stable profile name stored in snapshots.</param>
    /// <param name="initCycleClocks">The duration of the INIT cycle.</param>
    public Cdp1802Profile(string name, int initCycleClocks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (initCycleClocks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(initCycleClocks), "INIT duration must be positive.");
        }

        Name = name;
        Timing = new TimingConstants(8, initCycleClocks);
    }

    /// <summary>Gets the hardware profile with a 9-clock INIT cycle.</summary>
    public static Cdp1802Profile Hardware { get; } = new("cdp1802-hardware", 9);

    /// <summary>Gets the compatibility profile with an 8-clock INIT cycle.</summary>
    public static Cdp1802Profile MameCompatibility { get; } = new("cdp1802-mame", 8);

    /// <summary>Gets the stable profile name stored in snapshots.</summary>
    public string Name { get; }

    /// <summary>Gets the snapshot identity, including the INIT duration.</summary>
    public string Signature => $"{Name}/{Timing.InitCycleClocks}T";

    /// <summary>Gets the per-cycle timing values.</summary>
    public TimingConstants Timing { get; }
}
