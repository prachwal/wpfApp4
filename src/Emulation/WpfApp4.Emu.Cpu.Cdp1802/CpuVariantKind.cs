namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Exact base or extended CDP1800-series model represented by a processor.</summary>
public enum CpuVariantKind : byte
{
    /// <summary>CDP1802AC/3, the base model.</summary>
    Cdp1802,

    /// <summary>CDP1804AC with internal ROM, RAM and timer.</summary>
    Cdp1804Ac,

    /// <summary>CDP1805AC with internal RAM and timer.</summary>
    Cdp1805Ac,

    /// <summary>CDP1806AC with timer but no internal memory.</summary>
    Cdp1806Ac,
}
