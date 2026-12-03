namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Migawka karty wideo (CGA i MDA/Hercules): pamięć obu adapterów, rejestry 3D8h/3D9h i adres startu.
/// Komórki tekstowe i atrybuty nie są zapisywane: powstają z pamięci przy przywracaniu.
/// </summary>
public sealed record PcVideoState(
    byte[] CgaMemory,
    byte[] MonochromeMemory,
    ushort StartAddress,
    bool MonochromeSelected,
    bool CgaVideoEnabled,
    bool MonochromeVideoEnabled,
    bool CgaBlinkEnabled,
    bool MonochromeBlinkEnabled,
    byte CgaModeControl,
    byte CgaColorSelect,
    bool HerculesAdapter,
    bool HerculesGraphicsEnabled,
    bool HerculesGraphicsMode);
