using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Internal ROM/RAM overlay used by the 1804AC, 1805AC and 1806AC variants.</summary>
public sealed class VariantMemoryBus : IBus
{
    private readonly IBus external;
    private readonly CpuState state;
    private readonly LinePins pins;
    private readonly byte[] ram;
    private readonly byte[] rom;
    private readonly string romFingerprint;

    /// <summary>Initializes a new instance of the <see cref="VariantMemoryBus"/> class.</summary>
    /// <param name="external">The external memory bus.</param>
    /// <param name="variant">The configured variant.</param>
    /// <param name="state">The processor state that selects the hardware mode.</param>
    /// <param name="pins">The external pin levels, including ME.</param>
    public VariantMemoryBus(IBus external, CpuVariant variant, CpuState state, LinePins pins)
    {
        this.external = external ?? throw new ArgumentNullException(nameof(external));
        Variant = variant ?? throw new ArgumentNullException(nameof(variant));
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.pins = pins ?? throw new ArgumentNullException(nameof(pins));
        if (variant.RomImage.Length != variant.RomSize)
        {
            throw new ArgumentException("The internal ROM image has an unexpected size.", nameof(variant));
        }

        ram = new byte[variant.RamSize];
        rom = variant.RomImage.ToArray();
        romFingerprint = rom.Length == 0
            ? string.Empty
            : Convert.ToHexString(SHA256.HashData(rom)).ToLowerInvariant();
    }

    /// <summary>Gets the configured variant.</summary>
    public CpuVariant Variant { get; }

    /// <summary>Gets a read-only view of the internal RAM bytes.</summary>
    public ReadOnlyMemory<byte> Ram => ram;

    /// <summary>Gets the lowercase SHA-256 fingerprint of the internal ROM, or an empty string.</summary>
    public string RomFingerprint => romFingerprint;

    /// <inheritdoc />
    public byte Read(uint address)
    {
        var cpuAddress = unchecked((ushort)address);
        if (IsRam(cpuAddress))
        {
            return ram[cpuAddress - Variant.RamStart];
        }

        if (IsRom(cpuAddress))
        {
            return rom[cpuAddress - Variant.RomStart];
        }

        return external.Read(cpuAddress);
    }

    /// <inheritdoc />
    public void Write(uint address, byte value)
    {
        var cpuAddress = unchecked((ushort)address);
        if (IsRam(cpuAddress))
        {
            ram[cpuAddress - Variant.RamStart] = value;
            return;
        }

        if (IsRom(cpuAddress))
        {
            return;
        }

        external.Write(cpuAddress, value);
    }

    /// <summary>Replaces the internal RAM contents during restore.</summary>
    /// <param name="contents">The new RAM image.</param>
    public void LoadRam(ReadOnlySpan<byte> contents)
    {
        if (contents.Length != ram.Length)
        {
            throw new ArgumentException("Internal RAM image has an unexpected size.", nameof(contents));
        }

        contents.CopyTo(ram);
    }

    private bool IsRam(ushort address)
    {
        if (!CpuModeResolver.IsRunMode(state.Mode) || Variant.RamSize == 0)
        {
            return false;
        }

        if (Variant.Kind == CpuVariantKind.Cdp1804Ac && state.Mode == CpuMode.RunRomRam)
        {
            return address >= Variant.RamStart && address < Variant.RamStart + Variant.RamSize;
        }

        if (Variant.Kind is CpuVariantKind.Cdp1804Ac or CpuVariantKind.Cdp1805Ac)
        {
            return pins.MemoryEnable && address >= Variant.RamStart && address < Variant.RamStart + Variant.RamSize;
        }

        return false;
    }

    private bool IsRom(ushort address) =>
        Variant.RomSize > 0
        && state.Mode == CpuMode.RunRomRam
        && !IsRam(address)
        && address >= Variant.RomStart && address < Variant.RomStart + Variant.RomSize;
}
