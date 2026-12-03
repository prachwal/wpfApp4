namespace WpfApp4.Emu.Devices.Pc;

// Migawki układów PC do zapisu stanu (F5/F9). Każdy układ ma CaptureState/RestoreState w swojej klasie; tu tylko kształt danych.
// Stan konfiguracji sprzętowej (adresy, zworki, ROM) nie wchodzi do migawki: odtwarza ją ta sama płyta.

/// <summary>8259: rejestry IRR/ISR/IMR, wektor bazowy, sekwencja ICW i tryby OCW.</summary>
public sealed record Pic8259State(
    byte Request,
    byte InService,
    byte Mask,
    byte VectorBase,
    bool ReadInService,
    int InitializationStep,
    bool SingleMode,
    bool NeedsIcw4,
    bool AutoEoi,
    bool RotateInAutoEoi,
    bool SpecialMaskMode,
    bool BufferedMode,
    bool IsMaster,
    byte CascadeConfiguration,
    int PriorityBase);

/// <summary>Jeden kanał 8253: tryb, zatrzask, przeładowanie, odliczanie i wyjście.</summary>
public sealed record Pit8253ChannelState(
    int AccessMode,
    int Mode,
    bool WriteHighNext,
    bool ReadHighNext,
    bool CountLatched,
    ushort LatchedCount,
    ushort Reload,
    ushort WriteValue,
    ushort PendingReload,
    bool HasPendingReload,
    int Remaining,
    bool Running,
    bool Gate,
    bool Loaded,
    bool Bcd,
    bool Output);

/// <summary>8253 PIT: trzy kanały i reszta zegara wejściowego (1,19 MHz z zegara CPU).</summary>
public sealed record Pit8253State(long ClockRemainder, Pit8253ChannelState[] Channels);

/// <summary>8255 PPI: zatrzaski portów A/B/C, słowo sterujące, kolejka kodów klawiatury i liczniki opóźnień.</summary>
public sealed record Ppi8255State(
    byte[] Ports,
    byte Control,
    byte PortCInputs,
    long KeyboardClockLowCycles,
    long IrqDelayCycles,
    bool KeyboardResetPending,
    bool IbfA,
    bool ObfA,
    bool IntrInA,
    bool IntrOutA,
    bool IbfB,
    bool ObfB,
    bool IntrB,
    byte InputLatchA,
    byte InputLatchB,
    byte Inte,
    byte PortAInput,
    byte PortBInput,
    byte[] KeyboardScanCodes);

/// <summary>8237 DMA: adresy i liczniki bieżące i bazowe, tryby, żądania i flagi bajtu młodszego/starszego.</summary>
public sealed record Dma8237State(
    ushort[] Address,
    ushort[] Count,
    ushort[] BaseAddress,
    ushort[] BaseCount,
    byte[] Mode,
    bool[] BlockTransferActive,
    bool[] SingleRequestConsumed,
    bool[] ServiceActive,
    byte Command,
    byte TerminalCount,
    byte Request,
    byte Mask,
    byte Dreq,
    bool HighByte,
    int PriorityBase);

/// <summary>Port 80h (kody POST): bufor historii i licznik.</summary>
public sealed record PostCodePortState(byte[] History, int Next, long Count);

/// <summary>Kopiuje tablicę migawki do tablicy układu; zła długość to uszkodzony plik stanu.</summary>
internal static class PcChipStateArrays
{
    public static void Copy<T>(T[] source, T[] target, string name)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length != target.Length) throw new System.IO.InvalidDataException($"Stan układu: tablica {name} ma {source.Length} elementów, oczekiwano {target.Length}.");
        source.CopyTo(target, 0);
    }
}
