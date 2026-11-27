namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Niezmienny snapshot hosta cykli: licznik slotów i poziomy przerwań.</summary>
/// <param name="Version">Wersja kontraktu.</param>
/// <param name="CycleIndex">Liczba zaakceptowanych slotów.</param>
/// <param name="InterruptDelivery">Polityka dostarczania IRQ/NMI; element tożsamości, nie zmienia się przy restore.</param>
/// <param name="Interrupts">Poziomy źródeł przerwań.</param>
public sealed record C64CycleHostState(
    int Version,
    ulong CycleIndex,
    C64CpuInterruptDelivery InterruptDelivery,
    C64InterruptLinesState Interrupts)
{
    /// <summary>Bieżąca wersja kontraktu.</summary>
    public const int CurrentVersion = 1;
}
