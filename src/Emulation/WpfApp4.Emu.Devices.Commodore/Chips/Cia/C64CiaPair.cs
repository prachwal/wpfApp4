using System.Runtime.CompilerServices;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Devices.Cia;

namespace WpfApp4.Emu.Chips.C64.Cia;

/// <summary>Para układów CIA 6526 wpięta w host cykli: taktowanie, IRQ i NMI.</summary>
/// <remarks>
/// CIA1 i CIA2 to dwa egzemplarze tej samej klasy <see cref="Cia6526"/> z osobnym
/// stanem; różni je okablowanie. CIA1 zgłasza przerwania na linię IRQ, CIA2 na
/// IRQ i — opadającym zboczem — na pin NMI. Oba układy podają swoje poziomy jako
/// **osobne źródła** wspólnej linii (<see cref="C64CycleHost.SetIrqSource"/>),
/// żeby jedno urządzenie nie gasiło żądania drugiego; detekcję zbocza NMI
/// prowadzi host w <see cref="C64InterruptLines"/>. Taktowanie obu układów należy
/// do wołającego raz na cykl phi2.
/// </remarks>
public sealed class C64CiaPair
{
    private readonly Cia6526 _cia1;
    private readonly Cia6526 _cia2;
    private readonly C64CycleHost _host;

    /// <summary>Tworzy parę CIA i podpina jej linie do hosta.</summary>
    /// <param name="cia1">Układ okna <c>$DC00</c> (klawiatura, joysticki, IRQ).</param>
    /// <param name="cia2">Układ okna <c>$DD00</c> (NMI, bank VIC, IEC).</param>
    /// <param name="host">Host cykli odbierający poziomy IRQ/NMI.</param>
    /// <exception cref="ArgumentNullException">Jeden z argumentów jest <see langword="null"/>.</exception>
    public C64CiaPair(Cia6526 cia1, Cia6526 cia2, C64CycleHost host)
    {
        ArgumentNullException.ThrowIfNull(cia1);
        ArgumentNullException.ThrowIfNull(cia2);
        ArgumentNullException.ThrowIfNull(host);
        _cia1 = cia1;
        _cia2 = cia2;
        _host = host;
        _cia1.IrqLineChanged += _ => RefreshIrqLine();
        _cia2.IrqLineChanged += _ => RefreshIrqLine();
        RefreshIrqLine();
    }

    /// <summary>Układ CIA1 (okno <c>$DC00</c>).</summary>
    public Cia6526 Cia1 => _cia1;

    /// <summary>Układ CIA2 (okno <c>$DD00</c>).</summary>
    public Cia6526 Cia2 => _cia2;

    /// <summary>Adapter magistrali dla okna CIA1.</summary>
    public C64CiaBusAdapter Cia1Bus => C64CiaBusAdapter.ForCia1(_cia1);

    /// <summary>Adapter magistrali dla okna CIA2.</summary>
    public C64CiaBusAdapter Cia2Bus => C64CiaBusAdapter.ForCia2(_cia2);

    // perf-reviewed 2026-12-02: AggressiveInlining (commit 627c1f7, perf(c64)).
    /// <summary>Taktuje oba układy raz na cykl phi2.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Tick()
    {
        _cia1.Tick();
        _cia2.Tick();
    }

    /// <summary>Przelicza poziomy obu układów na wspólnej linii IRQ i na pinie NMI.</summary>
    /// <remarks>
    /// Obie linie /IRQ są open-drain na wspólnej szynie, więc poziom to suma: aktywne, gdy
    /// którykolwiek układ zgłasza. Każdy układ zgłasza tu **własny** poziom, a sumowanie i detekcję
    /// zbocza NMI prowadzi host — dzięki temu zgaszenie zatrzasku w jednym układzie nie kasuje
    /// żądania drugiego.
    /// </remarks>
    public void RefreshIrqLine()
    {
        _host.SetIrqSource(C64InterruptSource.Cia1, _cia1.IrqAsserted);
        _host.SetIrqSource(C64InterruptSource.Cia2, _cia2.IrqAsserted);
        _host.SetNmiSource(C64NmiSource.Cia2, _cia2.IrqAsserted);
    }
}
