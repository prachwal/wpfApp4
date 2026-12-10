using WpfApp4.Emu.Machines.Pet;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Klucz zabezpieczający 6702 z SuperPET (adresy $EFE0–$EFE3) na prawdziwej klasie <see cref="SuperPetDongle6702"/>. Model pochodzi z VICE
/// (osiem rejestrów przesuwnych, naprzemienne zapisy parzysty/nieparzysty) i nie ma dokumentacji sprzętowej, z którą dałoby się go porównać:
/// wartości wzorcowe w sprawdzeniach to wynik tego algorytmu, a nie pomiar z układu. Demo pilnuje więc protokołu (parzystość zapisu, brak skutków
/// odczytu, determinizm, reset, zapis i odczyt stanu), a nie kryptografii.
/// </summary>
public sealed class SuperPet6702Demo : ChipDemo
{
    private static readonly byte[] PairInputs = [0x01, 0x03, 0x81, 0xFF, 0x55, 0x01, 0x01, 0x01];
    private static readonly byte[] PairOutputs = [0xC6, 0x56, 0x44, 0x46, 0x04, 0xB5, 0x81, 0x53];

    private SuperPetDongle6702 _dongle = new();
    private int _writes;
    private int _ignored;

    public override string Id => "pet.dongle6702";
    public override string Chip => "Klucz 6702";
    public override string Group => "Commodore";
    public override string Title => "Klucz 6702 SuperPET — protokół zapisów i odczytów";
    public override string Description => "Układ zabezpieczający SuperPET: zapisy muszą następować parzysty (bit 0 = 0), nieparzysty (bit 0 = 1), a odpowiedź zmienia się tylko po parze. Odczyt nie ma skutków ubocznych. Model pochodzi z VICE, bez dokumentacji sprzętowej, więc wartości wzorcowe są wynikiem algorytmu, nie pomiarem układu.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("data", "Bajt zapisu", DemoParameterKind.Number, 0x01, 0, 255),
        new("write", "Zapis bajtu", DemoParameterKind.Action, 0),
        new("pair", "Para: 00, potem bajt z bitem 0 = 1", DemoParameterKind.Action, 0),
        new("read", "Odczyt ($EFE0)", DemoParameterKind.Action, 0),
        new("reset", "Reset klucza", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("protocol", "Protokół parzystości", "Po resecie odczyt = D6; zapis ze złym bitem 0 jest pomijany i nie przesuwa fazy; odczyt nie zmienia stanu.",
            ParameterKeys: ["data", "write", "read", "reset"]),
        new("sequence", "Sekwencja wzorcowa", "Osiem par (00, bajt nieparzysty) daje stałe odpowiedzi modelu VICE; ta sama sekwencja na drugim egzemplarzu i po resecie daje to samo.",
            ParameterKeys: ["data", "pair", "read", "reset"]),
        new("state", "Zapis i odczyt stanu", "Stan (rejestry przesuwne, wartość, faza) odtworzony w nowym egzemplarzu prowadzi do tych samych odpowiedzi; zły rozmiar stanu jest odrzucany.",
            ParameterKeys: ["data", "pair", "read", "reset"]),
    ];

    protected override void OnReset()
    {
        _dongle = new SuperPetDongle6702();
        _writes = 0;
        _ignored = 0;
    }

    protected override void OnStep(long cycles) { /* klucz nie ma zegara: stan zmienia się tylko zapisem */ }

    protected override void OnParameterChanged(string key, double value)
    {
        var data = (byte)(int)Values["data"];
        switch (key)
        {
            case "write" when value != 0:
                Write(data);
                break;
            case "pair" when value != 0:
                Write(0x00);
                Write((byte)(data | 1));
                break;
            case "read" when value != 0:
                Record("ODCZYT", $"{_dongle.Read():X2}");
                break;
            case "reset" when value != 0:
                _dongle.Reset();
                _writes = _ignored = 0;
                Record("RESET", "D6");
                break;
        }
    }

    private void Write(byte data)
    {
        var before = _dongle.CaptureState();
        _dongle.Write(data);
        var after = _dongle.CaptureState();
        _writes++;
        if (before.WantsOddInput == after.WantsOddInput)
        {
            _ignored++;
            Record("ZAPIS", $"{data:X2} pominięty: oczekiwano bitu 0 = {(before.WantsOddInput ? 1 : 0)}");
        }
        else
        {
            Record("ZAPIS", $"{data:X2} przyjęty, odpowiedź {after.Value:X2}");
        }
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "protocol" => ProtocolChecks(),
        "sequence" => SequenceChecks(),
        "state" => StateChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static void Pair(SuperPetDongle6702 dongle, byte odd)
    {
        dongle.Write(0x00);
        dongle.Write((byte)(odd | 1));
    }

    private static IEnumerable<DemoCheck> ProtocolChecks()
    {
        var dongle = new SuperPetDongle6702();
        yield return DemoCheck.Equal("Po resecie odczyt = D6", (byte)0xD6, dongle.Read());
        yield return DemoCheck.True("Odczyt nie zmienia stanu", dongle.Read() == 0xD6 && dongle.Read() == 0xD6 && !dongle.CaptureState().WantsOddInput, "D6 przy każdym odczycie, faza parzysta", $"{dongle.Read():X2}");

        dongle.Write(0x01);
        yield return DemoCheck.True("Pierwszy zapis z bitem 0 = 1 jest pomijany (oczekiwany parzysty)", !dongle.CaptureState().WantsOddInput && dongle.Read() == 0xD6, "faza parzysta, D6", $"faza nieparzysta = {dongle.CaptureState().WantsOddInput}");
        dongle.Write(0x00);
        yield return DemoCheck.True("Zapis parzysty przyjęty: faza przechodzi na nieparzystą, wartość bez zmiany", dongle.CaptureState().WantsOddInput && dongle.Read() == 0xD6, "faza nieparzysta, D6", $"faza nieparzysta = {dongle.CaptureState().WantsOddInput}, {dongle.Read():X2}");
        dongle.Write(0x00);
        yield return DemoCheck.True("Zapis parzysty w fazie nieparzystej jest pomijany", dongle.CaptureState().WantsOddInput, "faza nadal nieparzysta", $"faza nieparzysta = {dongle.CaptureState().WantsOddInput}");
        dongle.Write(0x01);
        yield return DemoCheck.True("Zapis nieparzysty zamyka parę: wartość się zmienia i faza wraca na parzystą", dongle.Read() == 0xC6 && !dongle.CaptureState().WantsOddInput, "C6, faza parzysta", $"{dongle.Read():X2}");

        dongle.Reset();
        yield return DemoCheck.Equal("Reset przywraca D6", (byte)0xD6, dongle.Read());
    }

    private static IEnumerable<DemoCheck> SequenceChecks()
    {
        var dongle = new SuperPetDongle6702();
        var observed = new byte[PairInputs.Length];
        for (var i = 0; i < PairInputs.Length; i++)
        {
            Pair(dongle, PairInputs[i]);
            observed[i] = dongle.Read();
        }

        yield return DemoCheck.Equal("Odpowiedzi na osiem par (wzorzec modelu VICE)", string.Join(' ', PairOutputs.Select(static b => $"{b:X2}")), string.Join(' ', observed.Select(static b => $"{b:X2}")));

        var twin = new SuperPetDongle6702();
        var again = new byte[PairInputs.Length];
        for (var i = 0; i < PairInputs.Length; i++)
        {
            Pair(twin, PairInputs[i]);
            again[i] = twin.Read();
        }

        yield return DemoCheck.True("Drugi egzemplarz daje te same odpowiedzi (determinizm)", observed.SequenceEqual(again), "identyczne", string.Join(' ', again.Select(static b => $"{b:X2}")));

        dongle.Reset();
        Pair(dongle, PairInputs[0]);
        yield return DemoCheck.Equal("Po resecie sekwencja zaczyna się od początku", PairOutputs[0], dongle.Read());

        var wrongParity = new SuperPetDongle6702();
        Pair(wrongParity, 0x03);
        var afterOne = wrongParity.Read();
        var pairedAgain = new SuperPetDongle6702();
        pairedAgain.Write(0x01);
        pairedAgain.Write(0x01);
        pairedAgain.Write(0x00);
        pairedAgain.Write(0x03);
        yield return DemoCheck.Equal("Zapisy z błędną parzystością nie wpływają na wynik pary", afterOne, pairedAgain.Read());
    }

    private static IEnumerable<DemoCheck> StateChecks()
    {
        var source = new SuperPetDongle6702();
        Pair(source, 0x03);
        Pair(source, 0x81);
        source.Write(0x00);
        var state = source.CaptureState();

        var restored = new SuperPetDongle6702();
        restored.RestoreState(state);
        yield return DemoCheck.Equal("Odtworzony egzemplarz ma tę samą wartość", source.Read(), restored.Read());
        yield return DemoCheck.True("… i tę samą fazę zapisu (czeka na nieparzysty)", restored.CaptureState().WantsOddInput, "faza nieparzysta", $"{restored.CaptureState().WantsOddInput}");

        source.Write(0xFF);
        restored.Write(0xFF);
        yield return DemoCheck.Equal("Kolejny zapis daje tę samą odpowiedź", source.Read(), restored.Read());

        state.ShiftRegisters[0] ^= 0xFF;
        yield return DemoCheck.True("Migawka jest kopią: zmiana tablicy nie rusza działającego klucza", !state.ShiftRegisters.SequenceEqual(source.CaptureState().ShiftRegisters), "różne tablice", "takie same");

        var bad = new SuperPetDongle6702();
        var threw = false;
        try { bad.RestoreState(new SuperPetDongleState(new int[3], 0, 0, false)); }
        catch (ArgumentException) { threw = true; }
        yield return DemoCheck.True("Stan z niewłaściwą liczbą rejestrów jest odrzucony", threw, "ArgumentException", threw ? "ArgumentException" : "brak wyjątku");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var state = _dongle.CaptureState();
        var views = new List<RegisterView>(12)
        {
            new("ODPOWIEDŹ", 0, state.Value),
            new("FAZA", 1, (byte)(state.WantsOddInput ? 1 : 0), state.WantsOddInput ? "oczekiwany nieparzysty" : "oczekiwany parzysty"),
            new("POPRZEDNI", 2, state.PreviousOddInput),
            new("ZAPISY", 3, (byte)Math.Min(_writes, 255), $"{_writes} (pominięte: {_ignored})"),
        };
        for (var i = 0; i < state.ShiftRegisters.Length; i++) views.Add(new($"REJESTR {i}", 4 + i, (byte)state.ShiftRegisters[i]));
        return views;
    }
}
