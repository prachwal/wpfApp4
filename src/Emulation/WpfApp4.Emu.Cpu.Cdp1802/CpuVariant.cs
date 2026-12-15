using Embersail.Core;

namespace Embersail.Cdp1802;

/// <summary>Hardware description and memory configuration of one exact CPU model.</summary>
/// <remarks>Static instances are templates; use <c>WithMemory</c> or a <see cref="CpuBuilder"/> preset to configure memory.</remarks>
public sealed class CpuVariant
{
    private readonly byte[] romImage;

    private CpuVariant(
        CpuVariantKind kind,
        string modelName,
        int romSize,
        int ramSize,
        bool hasTimer,
        ReadOnlySpan<byte> romImage,
        ushort romStart,
        ushort ramStart)
    {
        Kind = kind;
        ModelName = modelName;
        RomSize = romSize;
        RamSize = ramSize;
        HasTimer = hasTimer;
        this.romImage = romImage.ToArray();
        RomStart = romStart;
        RamStart = ramStart;
    }

    /// <summary>Gets the base CDP1802AC/3 variant.</summary>
    public static CpuVariant Cdp1802 { get; } = new(
        CpuVariantKind.Cdp1802,
        "CDP1802",
        0,
        0,
        hasTimer: false,
        ReadOnlySpan<byte>.Empty,
        0,
        0);

    /// <summary>Gets the CDP1804AC variant without a configured ROM image.</summary>
    public static CpuVariant Cdp1804Ac { get; } = new(
        CpuVariantKind.Cdp1804Ac,
        "CDP1804AC",
        2048,
        64,
        hasTimer: true,
        ReadOnlySpan<byte>.Empty,
        0,
        0);

    /// <summary>Gets the CDP1805AC variant.</summary>
    public static CpuVariant Cdp1805Ac { get; } = new(
        CpuVariantKind.Cdp1805Ac,
        "CDP1805AC",
        0,
        64,
        hasTimer: true,
        ReadOnlySpan<byte>.Empty,
        0,
        0);

    /// <summary>Gets the CDP1806AC variant.</summary>
    public static CpuVariant Cdp1806Ac { get; } = new(
        CpuVariantKind.Cdp1806Ac,
        "CDP1806AC",
        0,
        0,
        hasTimer: true,
        ReadOnlySpan<byte>.Empty,
        0,
        0);

    /// <summary>Gets the exact model family.</summary>
    public CpuVariantKind Kind { get; }

    /// <summary>Gets the model name stored in snapshots and traps.</summary>
    public string ModelName { get; }

    /// <summary>Gets the internal ROM size in bytes.</summary>
    public int RomSize { get; }

    /// <summary>Gets the internal RAM size in bytes.</summary>
    public int RamSize { get; }

    /// <summary>Gets a value indicating whether the model has a counter/timer.</summary>
    public bool HasTimer { get; }

    /// <summary>Gets the internal ROM image.</summary>
    public ReadOnlyMemory<byte> RomImage => romImage;

    /// <summary>Gets the internal ROM start address, aligned to 2 KiB.</summary>
    public ushort RomStart { get; }

    /// <summary>Gets the internal RAM start address, aligned to 64 bytes.</summary>
    public ushort RamStart { get; }

    /// <summary>Gets a value indicating whether the model has internal memory.</summary>
    public bool HasInternalMemory => RomSize > 0 || RamSize > 0;

    /// <summary>Gets a layout identity used to validate snapshots.</summary>
    public string LayoutSignature => $"{Kind}/{RomSize}/{RamSize}/{RomStart:X4}/{RamStart:X4}";

    /// <summary>Determines whether a hardware mode is legal for this variant.</summary>
    /// <param name="mode">The mode to check.</param>
    /// <returns><see langword="true"/> when the mode belongs to the model's CLEAR/WAIT table.</returns>
    public bool IsModeValid(CpuMode mode) => Kind switch
    {
        CpuVariantKind.Cdp1802 => mode is CpuMode.Load or CpuMode.Reset or CpuMode.Pause or CpuMode.Run,
        CpuVariantKind.Cdp1804Ac => mode is CpuMode.RunRomRam or CpuMode.Reset or CpuMode.Pause or CpuMode.RunRamOnly,
        CpuVariantKind.Cdp1805Ac or CpuVariantKind.Cdp1806Ac => mode is CpuMode.Run or CpuMode.Reset or CpuMode.Pause,
        _ => false,
    };

    /// <summary>Resolves the hardware mode for this model from the CLEAR and WAIT levels.</summary>
    /// <param name="pins">The external pin levels.</param>
    /// <returns>The model-specific hardware mode.</returns>
    public CpuMode ResolveMode(LinePins pins)
    {
        ArgumentNullException.ThrowIfNull(pins);
        return Kind switch
        {
            CpuVariantKind.Cdp1802 => CpuModeResolver.Resolve(pins),
            CpuVariantKind.Cdp1804Ac => (pins.ClearHigh, pins.WaitHigh) switch
            {
                (false, false) => CpuMode.RunRomRam,
                (false, true) => CpuMode.Reset,
                (true, false) => CpuMode.Pause,
                (true, true) => CpuMode.RunRamOnly,
            },
            CpuVariantKind.Cdp1805Ac or CpuVariantKind.Cdp1806Ac => (pins.ClearHigh, pins.WaitHigh) switch
            {
                (false, false) => throw new InvalidOperationException("CLEAR=WAIT=0 is not allowed on this model."),
                (false, true) => CpuMode.Reset,
                (true, false) => CpuMode.Pause,
                (true, true) => CpuMode.Run,
            },
            _ => throw new InvalidOperationException("Unknown CPU variant."),
        };
    }

    /// <summary>Returns a variant with the configured internal memory addresses and ROM image.</summary>
    /// <param name="rom">The ROM image; empty when the model has no ROM.</param>
    /// <param name="romStart">The ROM start address.</param>
    /// <param name="ramStart">The RAM start address.</param>
    /// <returns>The configured variant.</returns>
    public CpuVariant WithMemory(ReadOnlySpan<byte> rom, ushort romStart, ushort ramStart)
    {
        if (RomSize > 0 && rom.Length != RomSize)
        {
            throw new ArgumentException($"The {ModelName} ROM image must contain exactly {RomSize} bytes.", nameof(rom));
        }

        if (RomSize == 0 && !rom.IsEmpty)
        {
            throw new ArgumentException($"The {ModelName} model has no internal ROM.", nameof(rom));
        }

        if (RomSize > 0 && (romStart % 2048 != 0 || (int)romStart + RomSize > 0x10000))
        {
            throw new ArgumentOutOfRangeException(nameof(romStart), "ROM must start on a 2 KiB boundary inside 64 KiB.");
        }

        if (RamSize > 0 && (ramStart % 64 != 0 || (int)ramStart + RamSize > 0x10000))
        {
            throw new ArgumentOutOfRangeException(nameof(ramStart), "RAM must start on a 64-byte boundary inside 64 KiB.");
        }

        return new CpuVariant(Kind, ModelName, RomSize, RamSize, HasTimer, rom, romStart, ramStart);
    }
}
