using WpfApp4.Emu.Machines.Atari800.Chips;
using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Podstawowe, automatycznie sprawdzane scenariusze układów Atari 400/800.</summary>
public sealed class AtariChipDemo(string chip) : ChipDemo
{
    private static readonly DemoParameter GtiaMode = new("mode", "Tryb graficzny", DemoParameterKind.Choice, 0, 0, 3, Choices:
    [new(0, "Standardowy"), new(1, "GTIA 9 — 16 jasności"), new(2, "GTIA 10 — 9 kolorów"), new(3, "GTIA 11 — 16 barw")]);
    private static readonly DemoParameter[] GtiaParameters =
    [
        GtiaMode,
        new("sprites", "Gracze i pociski", DemoParameterKind.Toggle, 0, 0, 1),
        new("playerX", "HPOSP0 (pozycja gracza 0)", DemoParameterKind.Number, 0x80, 0x30, 0xC8),
        new("playerSize", "SIZEP0 (szerokość gracza 0)", DemoParameterKind.Choice, 0, 0, 3,
            Choices: [new(0, "normalna (8 taktów)"), new(1, "podwójna"), new(3, "poczwórna")]),
        new("prior", "PRIOR bity 0–3 (priorytet)", DemoParameterKind.Choice, 1, 0, 8,
            Choices: [new(1, "P0–3, potem PF0–3"), new(2, "P0–1, PF0–3, P2–3"), new(4, "PF0–3, potem P0–3"), new(8, "PF0–1, P0–3, PF2–3")]),
    ];
    private readonly AtariGtia _gtia = new();
    private readonly AtariPokey _pokey = new();
    private readonly AtariAntic _antic = new(_ => 0, new AtariGtia());
    private readonly short[] _audioBuffer = new short[1024];

    public override string Id => $"atari.{chip}";
    public override string Chip => chip.ToUpperInvariant();
    public override string Group => "Atari 800";
    public override string Title => $"Atari 800 — {Chip}: test podstawowy";
    public override string Description => chip switch
    {
        "antic" => "Sprawdza położenie rastra ANTIC, czas linii i liczbę linii obrazu NTSC.",
        "gtia" => "Sprawdza wejście wyzwalacza GTIA w logice aktywnej stanem niskim.",
        _ => "Sprawdza rejestr klawiatury POKEY i stan naciśnięcia klawisza.",
    };
    public override long ClockHz => AtariPokey.ClockHz;
    public override IReadOnlyList<DemoParameter> Parameters => chip == "gtia" ? GtiaParameters : [];

    public override IReadOnlyList<ChipScenario> Scenarios => chip != "gtia" ? [] :
    [
        new("basic", "Wyzwalacz i kolory pola gry", "Wyzwalacz gracza jest aktywny stanem niskim, a rejestry COLPF dają kolory pola gry.", null, ["mode"]),
        new("modes", "Tryby GTIA 9, 10 i 11", "PRIOR b6–7 przełącza interpretację 4-bitowych pikseli: 16 jasności, 9 kolorów z rejestrów lub 16 barw.", null, ["mode"]),
        new("pm", "Gracze i pociski — pozycja i szerokość", "HPOSP/HPOSM ustawiają pozycję w taktach koloru, SIZEP/SIZEM szerokość (0 i 2 = normalna, 1 = podwójna, 3 = poczwórna).",
            new Dictionary<string, double> { ["sprites"] = 1 }, ["sprites", "playerX", "playerSize"]),
        new("collision", "Kolizje i HITCLR", "Zatrzaski M0PF…P3PL zapamiętują zetknięcia z polem gry i obiektami aż do zapisu HITCLR.",
            new Dictionary<string, double> { ["sprites"] = 1 }, ["sprites", "playerX"]),
        new("priority", "Priorytety PRIOR i piąty gracz", "Bity 0–3 PRIOR wybierają, co zasłania co (gracze, PF0–1, PF2–3), a bit 4 łączy pociski w piątego gracza w kolorze COLPF3.",
            new Dictionary<string, double> { ["sprites"] = 1 }, ["sprites", "prior"]),
    ];
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events
        | (chip == "gtia" ? DemoCapabilities.Frame : chip == "pokey" ? DemoCapabilities.Audio | DemoCapabilities.Waveform : DemoCapabilities.None);

    protected override void OnReset()
    {
        _gtia.Reset();
        _pokey.Reset();
        _antic.Reset();
        if (chip == "gtia")
        {
            ConfigureGtiaFrame();
        }
        if (chip == "pokey")
        {
            Audio = new PcmRing();
            _pokey.Write(0, 8);
            _pokey.Write(1, 0xAF);
        }
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (chip == "gtia" && key is "mode" or "sprites" or "playerX" or "playerSize" or "prior") ConfigureGtiaFrame();
    }

    private void ConfigureGtiaFrame()
    {
        var mode = (int)Values["mode"];
        if (mode == 0)
        {
            _gtia.Write(0x1A, 0x00);
            _gtia.Write(0x16, 0xC4);
            _gtia.Write(0x17, 0x36);
            _gtia.Write(0x18, 0x68);
            _gtia.Write(0x19, 0x9A);
        }
        else
        {
            _gtia.Write(0x1A, mode == 1 ? (byte)0x00 : (byte)0x02);
            _gtia.Write(0x16, 0x2A);
            _gtia.Write(0x17, 0x6A);
            _gtia.Write(0x18, 0xAA);
            _gtia.Write(0x19, 0xEA);
        }
        var sprites = Values["sprites"] != 0;
        _gtia.Write(0x12, 0x46);
        _gtia.Write(0x13, 0x86);
        _gtia.Write(0x14, 0xC6);
        _gtia.Write(0x15, 0xE6);
        _gtia.Write(0x1B, (byte)((mode << 6) | (sprites ? (int)Values["prior"] : 0)));
        _gtia.Write(0x1E, 0);
        if (sprites)
        {
            // Gracz 0 (zmienny), gracz 1 (stały, $80) i pocisk 0: razem pokazują szerokość, kolizje i priorytety.
            _gtia.Write(0x00, (byte)Values["playerX"]);
            _gtia.Write(0x01, 0x80);
            _gtia.Write(0x04, 0x90);
            _gtia.Write(0x08, (byte)Values["playerSize"]);
            _gtia.Write(0x09, 0);
            _gtia.Write(0x0C, 0);
            _gtia.Write(0x0D, 0xFF);
            _gtia.Write(0x0E, 0x3C);
            _gtia.Write(0x11, 0x03);
        }
        else
        {
            for (var register = 0x0D; register <= 0x11; register++) _gtia.Write((uint)register, 0);
        }
        Span<byte> line = stackalloc byte[AtariGtia.Width];
        for (var y = 0; y < AtariGtia.Height; y++)
        {
            if (mode == 0)
                for (var x = 0; x < line.Length; x++) line[x] = (byte)(x / 80 + 1);
            else
                AtariGtiaPlayerMissile.FillHiresNibbles(line);
            _gtia.DrawPlayfieldLine(y, line, highResolutionText: mode != 0);
        }
    }

    protected override void OnStep(long cycles)
    {
        if (chip == "antic") _antic.Advance(cycles);
        if (chip == "pokey")
        {
            _pokey.Advance(cycles);
            int count;
            do
            {
                count = _pokey.ReadSamples(_audioBuffer);
                for (var index = 0; index < count; index++) EmitSample(_audioBuffer[index]);
            } while (count == _audioBuffer.Length);
        }
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (chip == "antic")
        {
            var antic = new AtariAntic(_ => 0, new AtariGtia());
            antic.Advance(AtariAntic.CyclesPerLine);
            yield return DemoCheck.Equal("Raster ANTIC po jednej linii", 1, antic.RasterLine);
            yield return DemoCheck.Equal("Licznik cykli linii po przepełnieniu", 0, antic.RasterCycle);
            yield return DemoCheck.Equal("Liczba linii rastra NTSC", 262, antic.TotalLines);
        }
        else if (chip == "gtia")
        {
            foreach (var check in RunAllScenarioChecks(values, cancellationToken)) yield return check;
        }
        else
        {
            var pokey = new AtariPokey();
            pokey.Write(0x0F, 3);
            pokey.SetKey(0x2A, shift: true);
            pokey.Advance(64L * 114 * 2);
            yield return DemoCheck.Equal("Kod klawisza z bitem Shift", 0x6A, pokey.Read(9));
            yield return DemoCheck.True("Klawisz wciśnięty", (pokey.Read(0x0F) & 0x70) == 0x70, "bit 6=1", $"SKSTAT={pokey.Read(0x0F):X2}");
            yield return DemoCheck.True("Shift wciśnięty", (pokey.Read(0x0F) & 0x08) == 0, "bit 3=0", $"SKSTAT={pokey.Read(0x0F):X2}");
        }
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return scenarioId switch
        {
            "basic" => BasicGtiaChecks(),
            "modes" => AtariGtiaPlayerMissile.ModeChecks(),
            "pm" => AtariGtiaPlayerMissile.PositionChecks(),
            "collision" => AtariGtiaPlayerMissile.CollisionChecks(),
            "priority" => AtariGtiaPlayerMissile.PriorityChecks(),
            _ => throw new KeyNotFoundException(scenarioId),
        };
    }

    private static IEnumerable<DemoCheck> BasicGtiaChecks()
    {
        var gtia = new AtariGtia();
        gtia.SetTrigger(0, true);
        yield return DemoCheck.Equal("Wyzwalacz gracza 0 (aktywny niski)", 0, gtia.Read(0x10));
        gtia.SetTrigger(0, false);
        yield return DemoCheck.Equal("Wyzwalacz po zwolnieniu", 1, gtia.Read(0x10));
        gtia.Write(0x16, 0xC4);
        gtia.Write(0x17, 0x36);
        gtia.Write(0x18, 0x68);
        gtia.Write(0x19, 0x9A);
        Span<byte> line = stackalloc byte[AtariGtia.Width];
        for (var x = 0; x < line.Length; x++) line[x] = (byte)(x / 80 + 1);
        gtia.DrawPlayfieldLine(0, line);
        yield return DemoCheck.True("GTIA rysuje kolorowe pole", gtia.Frame.ToArray().Distinct().Skip(1).Any(), "więcej niż jeden kolor", "kolory z rejestrów GTIA");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => chip switch
    {
        "antic" => [new("VCOUNT", 0x0B, _antic.Read(0x0B)), new("NMIST", 0x0F, _antic.Read(0x0F))],
        "gtia" => [new("TRIG0", 0x10, _gtia.Read(0x10)), new("CONSOL", 0x1F, _gtia.Read(0x1F)), new("PRIOR", 0x1B, _gtia.PriorityRegister),
            new("M0PF", 0x00, _gtia.Read(0x00)), new("P0PF", 0x04, _gtia.Read(0x04)), new("P1PF", 0x05, _gtia.Read(0x05)),
            new("M0PL", 0x08, _gtia.Read(0x08)), new("P0PL", 0x0C, _gtia.Read(0x0C)), new("P1PL", 0x0D, _gtia.Read(0x0D))],
        _ => [new("KBCODE", 0x09, _pokey.Read(9)), new("SKSTAT", 0x0F, _pokey.Read(0x0F))],
    };

    protected override DemoFrame? ReadFrame() => chip == "gtia"
        ? new(AtariGtia.Width, AtariGtia.Height, _gtia.Frame.ToArray(), _gtia.FrameVersion, 0.857,
            Values["mode"] == 0 ? (AtariGtia.Width, AtariGtia.Height) : (80, AtariGtia.Height))
        : null;
}
