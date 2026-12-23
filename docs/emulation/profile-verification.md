# Weryfikacja profili PC

## Smoke konfiguracji Generic PC 386

W buildzie Debug sprawdzono przez wbudowane MCP wybór `generic-pc-386`,
walidację kart, VGA i dysku, zmianę RAM 16384→8192→16384 KB, usunięcie
i ponowne zamontowanie koprocesora oraz odrzucenie RAM 123 KB. Konfigurację
zapisano do izolowanej biblioteki i odczytano ponownie z identycznymi kartami
i RAM. Zastosowanie konfiguracji uruchomiło FreeDOS 2043 do `C:\>` z kopii
lokalnego dysku. Konfigurator pokazuje procesor Intel 80386 i kartę
koprocesora 80387. Inspekcja MCP i zrzut potwierdziły widoczność etykiety.
To test funkcjonalny MCP, bez pomiaru wydajności i bez raportu L0/L2 dla 386.
Po próbach w lokalnych ustawieniach mogą pozostać wyłączone kopie `pc` i
`pc-2` z profilem `pc386-vga`. Nie usunięto ich z powodu braku potwierdzonej
własności. Zrzut z inspekcji zapisano lokalnie w
`artifacts/386-config-ui-check.png`.

## Cel i zakres

Narzędzie `tools/profile-verify` sprawdza niezmienniki mapowania L0 dla
IBM PC/XT 5160, PS/2 Model 30 i PC/AT 5170. Opcjonalny poziom L2 uruchamia
programy DOS na lokalnym obrazie dyskietki. Raporty JSON i Markdown zawierają
tryb taktowania, wyniki i czas w taktach emulowanej maszyny.
L0 sprawdza również szerokość magistrali skonstruowanego CPU.

## Stan

Obowiązuje dla wymienionych profili. Weryfikacja sprzętowych wartości odniesienia
pozostaje otwarta.

## Użycie

```powershell
dotnet run --project tools/profile-verify -c Release -- verify --all --timing fast --output artifacts/profile-reports
dotnet run --project tools/profile-verify -c Release -- verify --profile ibm-pc-5170 --timing exact --assets local-assets.json --output artifacts/profile-reports
```

Bez `--assets` L2 ma stan `skipped`. Z `--assets` brak pełnego wyniku L2
powoduje niezerowy kod wyjścia. Plik zasobów wskazuje lokalne pliki względne
wobec własnego katalogu lub ścieżki bezwzględne. Przykład struktury dla 5170
podaje umowne nazwy plików i znacznika wyniku.

```json
{
  "ibm-pc-5170": {
    "bios": "bios.rom",
    "videoRom": "ega.rom",
    "floppy": "dos-bench.img",
    "landmarkCommand": "SPEEDCOM /B /Q /01",
    "landmarkResult": "CPU Clock:\\s*(?<score>[0-9]+\\.[0-9]+)\\s*MHz",
    "landmarkCompletion": "Video\\s*:\\s*[0-9]+\\.[0-9]+\\s*chr/ms"
  }
}
```

Dla `--all` podaj wpis dla każdego profilu. Dyskietka musi uruchamiać DOS
do promptu i zawierać `DHRY8.EXE` dla XT/PS/2 lub `DHRY2.EXE` dla AT.
Próba L2 uruchamia maszynę z dyskietki. Dysk twardy i ROM XT-IDE nie są
montowane w tej próbie. L0 sprawdza wskazane niezmienniki CPU, płyty, zegara
i RAM, bez potwierdzania pełnego wyposażenia fizycznego.
Programy Dhrystone można zbudować ze [źródeł](../../tools/dos/bench/README.md).
Opcjonalny Landmark wymaga legalnego lokalnego programu. Powyższy przykład
dotyczy interaktywnego Landmark System Speed Test 2.00. Polecenie przyjmuje
nazwę DOS i opcjonalne przełączniki w formie `/B /Q /01`.
Wyrażenie `landmarkResult` musi dopasować jeden wiersz z dodatnią liczbą
w grupie `score`. W wersji 2.00 jest to oszacowanie CPU Clock w MHz
wyświetlane przez program. Pole `landmarkCompletion` wymaga późniejszego
znacznika ukończenia na ekranie. Tutaj jest nim wynik testu Video w chr/ms.
Bez tego pola narzędzie oczekuje promptu DOS po wyniku. Wzorce należy sprawdzić
dla używanej wersji programu. Narzędzie zapisuje dopasowany tekst i wynik.
Bez Landmark wynik L2 jest częściowy. Obrazy są montowane tylko do odczytu.

`fast` grupuje taktowanie urządzeń, a `exact` włącza dokładniejsze ścieżki CPU
i urządzeń dostępne w emulatorze. Żaden tryb nie gwarantuje zgodności każdego
cyklu z fizycznym komputerem. Czas Dhrystone pochodzi z liczby taktów BIOS-u
podanej przez program gościa, przy 18,2065 Hz. Szacunek cykli CPU wynika z tego
czasu i zegara profilu. `ObservationCycles` obejmuje wpisanie polecenia i
wykrycie wyniku. Dla Landmark czas samego benchmarku pozostaje nieznany.
Raport nie zawiera zewnętrznych wartości odniesienia ani oceny zgodności
z rzeczywistym sprzętem.
Katalog źródeł i porównanie z zewnętrznym emulatorem opisują
[odniesienia wydajności PC](profile-references.md).

## Weryfikacja

Przed testami CLI zbuduj projekt w Release wraz z zależnościami i przywróć
pakiety. Testy przebudowują samą aplikację z istniejących plików wynikowych.

```powershell
dotnet build tools/profile-verify -c Release
python -m unittest discover -s tools/profile-verify -p test_verify.py
```

Test `test_slow_dos_benchmarks` uruchamia się po ustawieniu
`WPFAPP4_PROFILE_ASSETS` na ścieżkę pliku z zasobami wszystkich trzech profili.
Wymaga lokalnych ROM-ów, dyskietek i Landmark. Testy bez tych materiałów
sprawdzają L0, raporty i błędne argumenty.

## Próby lokalne

L0 przeszedł dla wszystkich trzech profili. Dhrystone uruchomiono w DOS na
lokalnych kopiach dyskietek. Wyniki gościa wyniosły 517,8 D/s dla 5160 w `fast`,
996,0 D/s dla PS/2 30 w `fast` (866,3 w `exact`) i 1821,1 D/s dla 5170 w `fast`. Każdy pomiar
obejmował 364 takty BIOS-u. Próba 5160 użyła lokalnie przygotowanej dyskietki
360 KiB z plikami FreeDOS, PS/2 użył obrazu 720 KiB, a 5170 obrazu 1,2 MiB.
W trybie `fast` Landmark 2.00 wyświetlił CPU Clock 6,792 MHz dla 5160,
11,409 MHz dla PS/2 30 i 6,177 MHz dla 5170. Wszystkie trzy próby osiągnęły
wynik Video i L2 `pass`. Są to oszacowania Landmark w emulacji.
ROM-y, program Landmark, obrazy i raporty pozostają lokalne.
Wyniki nie stanowią sprzętowych wartości odniesienia.

## Konfigurator i MCP

Konfigurator odczytuje pojedyncze raporty JSON zapisane przez `--output`.
W checkout aplikacja szuka `machines/verification` w katalogach nadrzędnych
względem katalogu aplikacji. Gdy go nie ma, używa
`%LOCALAPPDATA%/WpfApp4/profile-verification`.
Można go zmienić ustawieniem `Emulation:ProfileVerificationDirectory`.
Zapisz raport w tym katalogu przez `--output` lub skopiuj plik
`ibm-pc-5160.json`, `ibm-ps2-30.json` lub
`ibm-pc-5170.json` po udanym przebiegu T10. Pliki zawierają wyniki i skróty
wejść, bez bajtów ROM-u.

Znaczek pojawia się po dopasowaniu konfiguracji do obsługiwanego presetu
oraz sprawdzeniu pól CPU, magistrali, RAM, zegara, trybu i pełnych wyników
L0 i L2. Odcisk konfiguracji SHA-256 wiąże raport z pełnym presetem.
Starsze raporty bez odcisku wymagają ponownego wygenerowania.
Zmieniona konfiguracja sprzętu, brak raportu, niepełny wynik lub
niezgodny tryb pozostawiają profil niezweryfikowany. Znaczek potwierdza
lokalny raport dla konfiguracji, w tym dostępność wyników benchmarków.
Raporty nie zawierają identyfikatora wersji emulatora i nie potwierdzają
zgodności sprzętowej. Po zmianie emulatora należy wykonać pomiary ponownie.

Narzędzie MCP `profile_verify` przyjmuje `machineId` istniejącej kopii
maszyny. Zwraca stan `verified`, `no-report`, `incomplete`,
`unmatched`, `invalid` lub `unsupported` oraz identyfikator profilu
i tryb, gdy są dostępne. Narzędzie odczytuje raport i nie uruchamia
benchmarku ani nie zmienia maszyny.

Bezgłowy test L4 gier DOS, scenariusze i porównanie raportów opisuje
[runner gier](../../tools/profile-verify/game-runner.md).
