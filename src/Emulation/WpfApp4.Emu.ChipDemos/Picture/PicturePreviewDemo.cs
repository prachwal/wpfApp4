namespace WpfApp4.Emu.ChipDemos.Picture;

/// <summary>
/// Demo „podgląd obrazka” dla jednego układu: pokazuje obraz (wzorzec testowy albo obraz podany przez <see cref="SetPicture"/>) w wybranym trybie graficznym tego układu.
/// Parametry: tryb, dithering. Dekodowanie plików graficznych nie należy do silnika; warstwa UI podaje obraz przez <see cref="SetPicture"/>
/// (wczytywanie plików z dysku: docs/import/t13-chipdemos.md §14).
/// Wynik auto: dla każdego trybu wzorzec testowy zakodowany i wyrenderowany przez układ musi zgadzać się piksel po pikselu z oczekiwaniem po kwantyzacji.
/// </summary>
public sealed class PicturePreviewDemo : ChipDemo
{
    private static readonly string[] DitherNames = ["bez ditheringu", "Floyd–Steinberg", "uporządkowany 4×4"];

    private readonly string _key, _chip, _group;
    private readonly IReadOnlyList<PictureMode> _modes;
    private PictureImage? _picture;
    private DemoFrame? _frame;
    private string _status = "";
    private bool _dirty = true;
    private long _version;

    public PicturePreviewDemo(string key, string chip, string group, IReadOnlyList<PictureMode> modes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (modes.Count == 0) throw new ArgumentException("Układ musi mieć co najmniej jeden tryb.", nameof(modes));
        (_key, _chip, _group, _modes) = (key, chip, group, modes);
    }

    public override string Id => $"picture.{_key}";
    public override string Chip => _chip;
    public override string Group => _group;
    public override string Title => $"{_chip} — podgląd obrazka w trybach graficznych";
    public override string Description => $"Koduje obraz w trybach graficznych układu {_chip} (paleta i ograniczenia komórek trybu), zapisuje go do pamięci układu i pokazuje ramkę wyrenderowaną przez układ.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Text;

    public IReadOnlyList<PictureMode> Modes => _modes;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("mode", "Tryb", DemoParameterKind.Choice, 0, 0, _modes.Count - 1, Choices: [.. _modes.Select(static (mode, index) => new DemoChoice(index, mode.Title))]),
        new("dither", "Dithering", DemoParameterKind.Choice, 1, 0, 2, Choices: [.. DitherNames.Select(static (name, index) => new DemoChoice(index, name))]),
    ];

    /// <summary>Podaje obraz do pokazania (null = wzorzec testowy).</summary>
    public void SetPicture(PictureImage? picture)
    {
        lock (Gate) { _picture = picture; _dirty = true; }
    }

    protected override void OnReset() { _dirty = true; }

    protected override void OnStep(long cycles) { }

    protected override void OnParameterChanged(string key, double value) { _dirty = true; }

    protected override DemoFrame? ReadFrame()
    {
        if (_dirty) Rerender();
        return _frame;
    }

    protected override string? ReadText()
    {
        if (_dirty) Rerender();
        return _status;
    }

    private void Rerender()
    {
        _dirty = false;
        var values = Values;
        var mode = _modes[Math.Clamp((int)values["mode"], 0, _modes.Count - 1)];
        var dither = (Dither)Math.Clamp((int)values["dither"], 0, 2);
        var source = _picture ?? PictureImage.TestPattern();
        var render = mode.Render(mode.Fit(source), dither);
        // piksel trybu zajmuje ScaleX × ScaleY pikseli ramki: proporcja piksela ramki = proporcja piksela trybu × ScaleY / ScaleX
        _frame = render.Frame with { Version = ++_version, PixelAspect = mode.PixelAspect * render.ScaleY / render.ScaleX, Resolution = (mode.Width, mode.Height) };
        _status = $"{mode.Title} · {DitherNames[(int)dither]} · {(_picture is null ? "wzorzec testowy" : "obraz użytkownika")}";
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        var pattern = PictureImage.TestPattern();
        foreach (var mode in _modes)
        {
            foreach (var dither in new[] { Dither.None, Dither.FloydSteinberg })
            {
                cancellationToken.ThrowIfCancellationRequested();
                var render = mode.Render(mode.Fit(pattern), dither);
                var mismatches = render.Mismatches();
                yield return DemoCheck.True($"{mode.Title} ({(dither == Dither.None ? "bez ditheringu" : "Floyd–Steinberg")}): ramka układu zgodna z kwantyzacją",
                    mismatches == 0, "0 różniących się pikseli", $"{mismatches} z {render.Width * render.Height}");
                var distinct = render.Expected.Distinct().Count();
                yield return DemoCheck.True($"{mode.Title}: obraz nie jest jednolity", distinct > 1, "więcej niż 1 kolor", $"{distinct} kolorów");
            }
        }
    }
}
