# MTX FDX — nominalne czasy READY i analiza zboczy

## Zakres

[Model C#](../../../../src/Emulation/WpfApp4.Emu.Machines.Mtx/MtxFdxController.cs) przywraca RY5 na nominalnym następnym INDEX po OUT 45h. RY5 i RY8 są aktywne niskim poziomem. Dla napędu 8″ OUT 45h nie kasuje RY8. [Opis schematu FDC1](mtx-fdx-hdx.md) przedstawia połączenia E2/E3 i niepewność C4.

[Instrukcja QumeTrak 142](https://www.lo-tech.co.uk/downloads/manuals/qume/QumeTrak-142-floppy-drive.pdf) podaje 300 obr./min dla napędu 5,25″. [Karta SN74LS123](https://www.ti.com/lit/ds/symlink/sn74ls123.pdf) opisuje układ monostabilny. Model nie wyznacza czasów RC, szerokości impulsu INDEX, opóźnień propagacji ani rozruchu silnika. Domyślne 4 MHz i 300 obr./min dają 800 000 cykli na obrót. Parametr RPM zmienia wspólny okres modelu, także dla scenariusza 8″. C# używa stałego okresu 300 obr./min.

## Generator i analiza

```powershell
python scripts/material-manifest.py init "$env:USERPROFILE\emulator-materials"
python scripts/fdx-ready-timing.py generate "$env:USERPROFILE\emulator-materials" nominal --clock-hz 4000000 --rpm 300 --phase-cycles 0
python scripts/fdx-ready-timing.py analyze "$env:USERPROFILE\emulator-materials\synthetic\nominal.csv" "$env:USERPROFILE\emulator-materials" nominal-report --kind synthetic_fixture --resolution-ns 250
```

Generator tworzy osobne próby przed, na i po INDEX, wielokrotny OUT45, brak nośnika i INDEX, reset, odpięcie i ponowne włożenie nośnika, wybór napędu 8″ oraz zmianę wyboru i wyłączenie wyboru. Początkowo napędy 0 i 1 mają nośniki, a napęd 0 jest wybrany. Przy zbiegu czasu INDEX i OUT najpierw obsługiwany jest INDEX. Ułamkowy okres obrotu jest liczony dokładnie, a znaczniki nanosekund są zaokrąglane w górę. Zdarzenia ułamkowe oznaczają idealną fazę, nie pomiar zegara CPU.

CSV ma nagłówek `trial,signal,t_ns,level`. `INDEX` i `OUT45` mają znormalizowane zbocza narastające. `RY5` i `RY8` zachowują poziom elektryczny, w którym 0 oznacza gotowość. Opcjonalne znaczniki `RESET`, `SELECT5`, `SELECT8`, `DESELECT`, `EJECT` i `INSERT` mają aktywny poziom 1. Generator zapisuje znaczniki impulsowe jako parę 1/0 w tym samym czasie. Nie określają szerokości fizycznego impulsu. Przy jednakowym czasie kolejność wierszy rozstrzyga kolejność zdarzeń.

Analizator przyjmuje również lokalny zapis sprzętowy z tymi kolumnami. Podaj `--kind hardware_capture`, `--drive 5` lub `8`, `--resolution-ns` i opcjonalnie `--notes` z konfiguracją napędu, płytki, wartościami R/C i polaryzacją. Pierwszy poziom RY jest bazą, dlatego zapis powinien zaczynać się przed OUT45. Inne sygnały, np. E2Q, pozostają poza korelacją. Raport rozdziela próby, podaje opóźnienia i min/medianę/max, wykrywa brak zboczy, wcześniejsze RY5, przerwanie oraz zastąpienie kolejnym OUT45. Przy nieznanym napędzie oznacza brak konfiguracji. Rozdzielczość jest zapisywana jako metadane pomiaru i nie wyznacza tolerancji modelu.

## Weryfikacja

```powershell
python -m unittest discover -s scripts -p test_mtx_fdx_timing.py
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Mtx.Tests/WpfApp4.Emu.Machines.Mtx.Tests.csproj --nologo -v minimal
python scripts/check-mtx-fdx-timing-csharp.py
```

Ostatnie polecenie porównuje poziomy READY z bieżącą kompilacją C# przy 300 obr./min, na granicach zdarzeń i po obu ich stronach. Wymaga .NET 10 i zbudowanego modułu MTX. Zgodność potwierdza model programowy. Pomiar INDEX/E2Q/RY5/RY8 oraz wartości C4 na rzeczywistej płytce pozostaje otwarty.
