# Zgodność profili PC

Poziomy opisują zakres dowodu. Wynik jednego poziomu nie potwierdza pozostałych.

| Poziom | Co sprawdzamy | Narzędzie |
|---|---|---|
| L0 | Mapowanie płyty, CPU, szerokość magistrali, zegar i RAM | [Weryfikator](profile-verification.md) |
| L1 | POST i rozruch systemu z wybranego nośnika | Rozruch DOS w weryfikatorze L2 |
| L2 | Wyniki Dhrystone i Landmark z uruchomionego DOS | Weryfikator profili |
| L3 | Zachowanie urządzeń i programów diagnostycznych | Testy układów i scenariusze celowane |
| L4 | Scenariusze gier, obraz, audio i porównanie przebiegów | [Runner gier](../../tools/profile-verify/game-runner.md) |

L1 i L3 nie mają osobnych zbiorczych werdyktów w CLI weryfikatora.
Wyniki zależą od wersji BIOS-u, nośnika, trybu taktowania i konfiguracji.

## Raporty regresji

[Raporty](../../machines/verification/README.md) zawierają L0 dla 5160,
PS/2 30 i 5170 oraz L2 dla 5160 i 5170. PS/2 30 ma L2 pominięty.
Natywny rozruch PS/2 wymaga zweryfikowanego lokalnego BIOS-u. GLaBIOS użyty
w próbie zgłosił błąd klawiatury z aktywnym interfejsem planarnym.

Zbuduj weryfikator w Release. Zasoby wskazuje lokalny plik opisany w
[instrukcji weryfikatora](profile-verification.md). Dla 5160 użyto wariantu
GLaBIOS 0.4.3-emu. Skróty wejść muszą odpowiadać raportom.

```powershell
dotnet build tools/profile-verify/profile-verify.csproj -c Release
$env:WPFAPP4_PROFILE_ASSETS = "C:\local\assets.json"
python -m unittest discover -s tools/profile-verify -p "test_baselines.py" -v
```

Test Slow uruchamia L2 dla profili z zapisanym pomiarem, a dla PS/2 sprawdza
L0. Wymaga trybu fast i identycznych skrótów konfiguracji oraz wejść.
Domyślna tolerancja wyniku benchmarku wynosi 5%. Pomiar czasu hosta nie
wpływa na werdykt. Bez zmiennej środowiskowej test Slow jest pomijany.
Raporty nie dowodzą zgodności cyklowej z fizycznym komputerem.

Przepływ GitHub Actions „PC compatibility” uruchamia się ręcznie.
Opcja `slow` wymaga własnego runnera Windows z etykietą `wpfapp4-dos`
i zmiennej repozytorium `WPFAPP4_PROFILE_ASSETS` wskazującej lokalny plik
zasobów. Pliki BIOS-u, DOS i benchmarków nie są przesyłane do CI.
