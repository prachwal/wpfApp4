using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

/// <summary>
/// Niezmiennik zegara IRQ0: PIT kanał 0 w trybie 3 z licznikiem 0 (65536) daje zbocze narastające co 65536 taktów
/// zegara 1,193182 MHz = 4 takty CPU każdy, czyli co 262 144 cykli CPU (4 772 727 / 18,2065). Test bez ROM-ów:
/// niezależnie od rozkładu porcji cykli (także nierównych, nie wielokrotności 4) odstępy między zboczami mają być
/// 262 144 (przeniesiona reszta ułamkowa), bez utraty i bez dublowania taktów.
/// </summary>
public sealed class Pit8253CycleInvariantTests
{
    private const long CyclesPerBiosTick = 262_144; // 65536 × 4

    private static (Pit8253 Pit, List<long> Edges) Setup()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36); // kanał 0, zapis LSB+MSB, tryb 3, binarnie
        pit.Out(0x40, 0x00);
        pit.Out(0x40, 0x00); // 0 = 65536
        var edges = new List<long>();
        long clock = 0;
        pit.ChannelOutputChanged += (channel, output) => { if (channel == 0 && output) edges.Add(clock); };
        return (pit, edges);
    }

    [Fact]
    public void Channel0_Mode3_RisingEdgesAre262144CpuCyclesApart_ForIrregularChunks()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 0x00);
        pit.Out(0x40, 0x00);
        var edges = new List<long>();
        long clock = 0;
        pit.ChannelOutputChanged += (channel, output) => { if (channel == 0 && output) edges.Add(clock); };

        // Porcje 3 i 5 cykli (nie wielokrotności zegara PIT): reszta ułamkowa musi się przenosić między wywołaniami.
        long total = CyclesPerBiosTick * 50;
        for (var i = 0; total > 0; i++)
        {
            var chunk = Math.Min(total, i % 2 == 0 ? 3 : 5);
            pit.Advance(chunk);
            clock += chunk;
            total -= chunk;
        }

        Assert.Equal(50, edges.Count);
        // Każde zbocze zapisujemy z dokładnością do porcji (≤5 cykli); średni odstęp musi być dokładnie 262 144 w granicach 1 cyklu.
        var mean = (edges[^1] - edges[0]) / (double)(edges.Count - 1);
        Assert.InRange(mean, CyclesPerBiosTick - 1.0, CyclesPerBiosTick + 1.0);
        for (var i = 1; i < edges.Count; i++)
            Assert.InRange(edges[i] - edges[i - 1], CyclesPerBiosTick - 5, CyclesPerBiosTick + 5);
    }

    [Fact]
    public void Channel0_SplitAdvanceEqualsSingleAdvance()
    {
        // Ten sam łączny czas podany jednym wywołaniem albo tysiącem drobnych nie może zmienić liczby zboczy.
        var (oneShot, oneShotEdges) = Setup();
        oneShot.Advance(CyclesPerBiosTick * 7 + 2);

        var (chunked, chunkedEdges) = Setup();
        for (var i = 0; i < (CyclesPerBiosTick * 7 + 2) / 2; i++) chunked.Advance(2);

        Assert.Equal(oneShotEdges.Count, chunkedEdges.Count);
        Assert.Equal(7, chunkedEdges.Count);
    }

    [Fact]
    public void Channel0_Mode3_OddSplitOfPitClockIsNotLost()
    {
        // Cztery porcje po 1 cyklu = jeden takt PIT: po 65536 taktach (262 144 cykli) musi być dokładnie jedno zbocze.
        var (pit, edges) = Setup();
        for (var i = 0; i < CyclesPerBiosTick; i++) pit.Advance(1);
        Assert.Single(edges);
    }
}
