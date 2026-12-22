# T72 — pakiet narzędzi DOS

Weryfikator odczytuje katalog `C:\\TOOLS` obrazu FAT12/16 i zapisuje skróty
plików, scenariusze L4, zrzuty PPM oraz raporty JSON. Obraz jest montowany
tylko do odczytu. Raport `summary.json` obejmuje wszystkie siedem nazw.
Nie zawiera programów DOS ani ROM-ów.

## Uruchomienie

Zbuduj [runner L4](../../tools/profile-verify/game-runner.md). Skopiuj
[przykład ustawień](../../tools/dos/bench/t72-assets.example.json) do lokalnego
katalogu i wpisz ścieżki do własnych ROM-ów oraz obrazu z programami.
Ścieżki względne odnoszą się do katalogu pliku ustawień.

```powershell
dotnet build tools/profile-verify/profile-verify.csproj -c Release --nologo -v minimal
python tools/dos/bench/verify_package.py --help
python tools/dos/bench/verify_package.py --assets C:/local/t72-assets.json --output C:/local/inventory --inventory-only
python tools/dos/bench/verify_package.py --assets C:/local/t72-assets.json --output C:/local/t72-run
```

Katalog wyjściowy musi być pusty lub nie istnieć. Opcja `--program TOPBENCH`
ogranicza próbę do jednego programu. `--observe-cycles` ustala moment zrzutu
programów interaktywnych. `--timeout-cycles` ogranicza oczekiwanie na wynik
TOPBENCH. Weryfikator wpisuje polecenie i naciska Enter po milionie cykli.
Kod wyjścia 1 oznacza brak pełnego zaliczenia, a 2 błąd danych lub uruchomienia.

TOPBENCH działa z opcją `/i` i musi wyświetlić dodatni wynik oraz pięć
metryk. Pozostałe programy otrzymują stan `observed` po wykonaniu okna
obserwacji. Ich zrzuty wymagają sprawdzenia. W szczególności JOYCHECK
potrzebuje zmian wejścia joysticka. Samo uruchomienie nie potwierdza osi ani
przycisków. Nie są rozpoznawane nieudokumentowane formaty wyników pozostałych
programów.

## Wyniki lokalne

Przeszukanie 18 lokalnych obrazów HDD w katalogu `wpf-app/images` nie
znalazło `LAUTSPRE`, `JOYCHECK`, `TESTIT`, `GBENCH`, `JCBENCH4` ani
`3DBENCH`. W sprawdzonych obrazach istnieje `WPFAPP/TOOLS/IMGVIEW.EXE`.
Wpis trackera opisuje inny stan obrazów. Licencje i wersje tych sześciu
programów pozostają niepotwierdzone. Nie pobrano ich ani nie zastąpiono
syntetycznymi odpowiednikami.

Do próby TOPBENCH użyto oficjalnego
[wydania 0.40c](https://github.com/MobyGamer/TOPBENCH/releases/tag/0.40c)
oraz [licencji MIT projektu](https://github.com/MobyGamer/TOPBENCH/blob/master/LICENSE).
Archiwum `TOPBV40C.ZIP` ma SHA-256
`DE3EBAE63F0E7BFF5B5B8CB513E96FF90480C1235F188E666A00F69894AD81E6`.
`TOPBENCH.EXE` ma SHA-256
`C739A73C6955D9798CFEAE2D7B0C46011FDC9F943071ECF2BB730EBF4EAB52EB`.
Nagłówek programu podaje wersję 0.40b. Plik umieszczono w `C:\\TOOLS`
nowej lokalnej kopii obrazu FreeDOS dla 5150. Oryginał zachowano bez zmian.

| Tryb | Score | Memory | Addressing | Opcodes | Video | 3D opcodes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| fast | 5 | 3547 | 1652 | 1305 | 1728 | 1380 |
| exact | 3 | 5456 | 1845 | 1713 | 2624 | 1813 |

Czasy metryk podano w mikrosekundach według wyjścia `TOPBENCH /i`.
Dwa przebiegi exact dały identyczne zrzuty, cykle i RMS. Pierwsza próba
exact z natychmiastowym Enter zatrzymała się na wpisanym poleceniu.
Rozdzielenie tekstu i Enter usunęło ten problem w powtórzeniu.
Wyniki opisują emulację i nie potwierdzają zgodności z fizycznym PC.
Lokalne raporty pozostają w `artifacts/t72-topbench-0.40c/`.
