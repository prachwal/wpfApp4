# Pomiar gotowości VDC w C128

## Publiczne próby z fizycznego C128

Test `PublicVdcProgramsDistinguishReadyPolling` uruchamia programy `vdctest1.prg`
i `vdctest2.prg` z [VDCVICEtesting](https://github.com/xahmol/VDCVICEtesting/tree/c067430b4c01f425ec4692fa8ee4a55955e98039).
Pierwszy czeka na gotowość, drugi pomija oczekiwanie. Test sprawdza liczbę
zapisanych bajtów przy aktywnym obrazie. Próba potwierdza zachowanie jakościowe,
a czas zajętości nadal wymaga pomiaru sprzętowego. Pliki PRG pozostają lokalne.

Po pobraniu obu plików do jednego katalogu ustaw `WPFAPP_C128_VDC_TEST_DIR` na
jego ścieżkę i uruchom test projektu `WpfApp4.Emu.Machines.C128.Tests` z lokalnymi
ROM-ami C128 i C64.

Publiczne [zdjęcie drugiej próby](https://github.com/xahmol/VDCVICEtesting/blob/c067430b4c01f425ec4692fa8ee4a55955e98039/vdctest2realiron.png)
pozwala oszacować liczbę kolejnych wypełnionych znaków. Po pobraniu zdjęcia
uruchom `python tools/diagnostics/c128/count_screen_cells.py zdjęcie.png --grid 10 8 880 550 80 25`.
Wymagana jest biblioteka Pillow. Siatka dotyczy tego zdjęcia, a pierwszy znak
wyznacza jasność wzorca. Wynik wynosi około 1215 znaków. Test emulatora
wypisuje liczbę zapisów bez oczekiwania w szczegółowym wyniku testu.
Zdjęcie nie określa fazy rastra ani prędkości CPU, więc różnica względem
emulatora nie wyznacza samodzielnie czasu zajętości VDC.

Zbuduj program poleceniem `python tools/diagnostics/c128/build.py vdc-ready.prg`.
Wczytaj PRG w trybie natywnym C128 i uruchom przez `RUN`. Program przełącza
8502 na 1 MHz na czas pomiaru i przywraca poprzednią prędkość. Każda z 33 cyfr
odpowiada kolejnemu opóźnieniu od 0 do 32 instrukcji NOP, po 2 cykle każda.
`1` oznacza ustawiony bit gotowości, `0` oznacza zajęty VDC. Odczyt rejestru
statusu następuje po skoku pośrednim i dodatkowych NOP. Skok i odczyt również
zużywają cykle.

Zapisz wynik wraz z wersją VDC, trybem PAL/NTSC i ustawieniami obrazu. Powtórz
pomiar przy włączonym i wyłączonym obrazie 80-kolumnowym. Program zmienia R19
i pozostawia go na zero. Uruchom go po zapisaniu pracy w BASIC-u.

Pomiar dotyczy zapisu R19.

## Bloki VRAM

Uruchom `python tools/diagnostics/c128/build.py --block vdc-block-ready.prg`.
Po wczytaniu i `RUN` program wypisuje 32 liczby szesnastkowe. Pierwsze 16
dotyczy wypełniania, kolejne 16 kopiowania. Kolejność długości wynosi
1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128 i 256 bajtów.
Próby wokół 8, 16 i 24 bajtów pozwalają sprawdzić granice bloków opisane
w [zgłoszeniu VICE](https://sourceforge.net/p/vice-emu/bugs/2049/).
Liczba oznacza liczbę dodatkowych
instrukcji NOP przed pierwszym odczytem gotowości. Każdy NOP trwa 2 cykle CPU.
Skok po zapisie i odczyt statusu też zajmują cykle. `A1` oznacza przekroczenie
zakresu pomiaru. Powtórz pomiar przy różnych ustawieniach obrazu i zapisz
wersję VDC oraz PAL/NTSC. Program zmienia rejestry i obszary VRAM w okolicy
`$2800` i `$3000`. Przed uruchomieniem zapisz pracę i przygotuj reset C128.

Test `BlockReadyProbeRunsOnTheEmulatedVdc` uruchamia złożony PRG w emulatorze.
Wskaż jego ścieżkę w `WPFAPP_C128_BLOCK_PROBE`. Test wymaga lokalnych ROM-ów
C128 i C64. Sprawdza zakończenie programu i wzrost czasu gotowości dla bloków.

Wyniki należy zebrać na fizycznym C128 przed kalibracją modelu. Problem opisano
również w [zgłoszeniu VICE](https://sourceforge.net/p/vice-emu/bugs/2049/).

## Liczniki adresów blokowych

`python tools/diagnostics/c128/build.py --count vdc-block-count.prg`

Uruchom PRG przez `RUN` w trybie C128. Każda ośmiocyfrowa grupa zawiera
R18/R19 (adres docelowy) i R32/R33 (adres źródłowy) po operacji.
Pierwsze osiem grup dotyczy wypełniania, kolejne kopiowania. Wartości R30
to kolejno 0, 1, 7, 8, 9, 15, 16 i 255. Zapisz wynik z wersją VDC.
Program nadpisuje fragmenty VRAM i przywraca R24 oraz prędkość CPU.

Test `BlockCountProbeReportsUpdatedAddresses` uruchamia program w emulatorze
po ustawieniu `WPFAPP_C128_COUNT_PROBE` na ścieżkę PRG. Pomiar na fizycznym
VDC jest potrzebny do rozstrzygnięcia rozbieżnych opisów licznika w
[instrukcji Commodore](https://www.pagetable.com/docs/Commodore%20128%20Programmer%27s%20Reference%20Guide.pdf).

## Odczyt i zapis VRAM

Według [instrukcji Commodore](https://www.pagetable.com/docs/Commodore%20128%20Programmer%27s%20Reference%20Guide.pdf#page=337)
zapis R18/R19 uruchamia odczyt do zatrzasku R31. Odczyt R31 zwiększa adres
i pobiera następny bajt. Model zachowuje zatrzask w migawce. Czas operacji
pozostaje przybliżony i wymaga pomiaru sprzętowego.

`python tools/diagnostics/c128/build.py --access vdc-access.prg`

Uruchom przez `RUN` w trybie C128. Program zapisuje cztery bajty od
`$2FFE`, ustawia adres ponownie i odczytuje cztery bajty. Każda grupa
ośmiu cyfr szesnastkowych zawiera bajt danych, status VDC oraz R18/R19
po operacji. Pierwsze cztery grupy dotyczą zapisów, kolejne odczytów.
Status jest pobierany bezpośrednio po zapisie lub po instrukcji PHA
(3 cykle) po odczycie. Zapisz wynik wraz z wersją VDC,
PAL/NTSC i ustawieniami obrazu. Program przywraca adres aktualizacji i
prędkość CPU, lecz nadpisuje wskazany obszar VRAM. Zapisz pracę przed próbą.

Test `AccessProbeReportsSequentialVramAddresses` uruchamia PRG z ROM-ami
po ustawieniu `WPFAPP_C128_ACCESS_PROBE` na jego ścieżkę. Sprawdza dane
i przejście adresu przez granicę strony w emulatorze.

Zapisz wyniki sprzętu i emulatora w osobnych plikach tekstowych. Porównaj je
poleceniem `python tools/diagnostics/c128/compare_access.py hardware.txt emulator.txt`.
Skrypt porównuje dane, bit gotowości, bit wygaszania pionowego i adres.
Kod wyjścia 1 oznacza różnice, a 2 oznacza nieprawidłowy plik.

## Zapis R31 podczas zajętości

`python tools/diagnostics/c128/build.py --write-sweep vdc-write-sweep.prg`

Uruchom przez `RUN` w trybie C128. Powtórz próbę przy aktywnym obrazie
80-kolumnowym i podczas wygaszania. Program wymusza 1 MHz, a po zapisie R19
próbuje zapisać `$A5` do R31 z opóźnieniem od 0 do 16 instrukcji NOP.
Każda grupa ośmiu cyfr zawiera numer próby, status po zapisie, R19 po próbie
i odczytany bajt VRAM. `$5A` oznacza zachowany znacznik, `$A5` przyjęty zapis.
Skok pośredni i instrukcje dostępu do VDC również zajmują cykle.
Program nadpisuje VRAM pod `$3000`, przywraca R18/R19 i prędkość CPU.
Zapisz wynik wraz z wersją VDC i PAL/NTSC.

Test `WriteSweepReportsWhetherBusyWritesReachedVram` sprawdza wykonanie PRG
w emulatorze po ustawieniu `WPFAPP_C128_WRITE_SWEEP` na ścieżkę pliku.
Pomiar na fizycznym C128 pozostaje konieczny do kalibracji.

Aby porównać wyniki, przepisz 17 ośmiocyfrowych grup z ekranu do pliku tekstowego.
Test może zapisać identyczny format dla emulatora po ustawieniu
`WPFAPP_C128_WRITE_SWEEP_OUTPUT` na ścieżkę pliku. Porównanie sprawdza gotowość,
wygaszanie, adres i dane dla każdego opóźnienia.

```powershell
$env:WPFAPP_C128_WRITE_SWEEP = (Resolve-Path vdc-write-sweep.prg).Path
$env:WPFAPP_C128_WRITE_SWEEP_OUTPUT = 'C:\captures\emulator.txt'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.C128.Tests --filter FullyQualifiedName~WriteSweepReportsWhetherBusyWritesReachedVram
python tools/diagnostics/c128/compare_write_sweep.py C:\captures\hardware.txt C:\captures\emulator.txt
Remove-Item Env:\WPFAPP_C128_WRITE_SWEEP, Env:\WPFAPP_C128_WRITE_SWEEP_OUTPUT
```

Kod wyjścia porównania 1 oznacza różnice, a 2 nieprawidłowy zapis. Zachowaj
ustawienia obrazu i wersję VDC razem z wynikiem.

## Pomiar bloków z rozdzielczością jednego cyklu

`python tools/diagnostics/c128/build.py --block-cycles vdc-block-cycles.prg`

Uruchom przez `RUN`. Program wykonuje dwie serie dla tych samych długości
co próba `--block`. Pierwsze 32 liczby szesnastkowe oznaczają liczbę NOP
w pierwszej serii, kolejne 32 w drugiej. Druga seria dodaje trzy cykle
instrukcją `BIT` strony zerowej. Dla pary wyników `n`, `m` dodatkowe
opóźnienie wynosi `min(2*n, 2*m+3)` cykli. Odczyt statusu obejmuje też
stały narzut 12 cykli od końca zapisu R30. Wynik zerowy oznacza, że
gotowość mogła nastąpić wcześniej. Wartość `A1` oznacza przekroczenie zakresu.
Program wymusza 1 MHz i nadpisuje VRAM w okolicy `$2800` oraz `$3000`.
Powtórz pomiar przy aktywnym obrazie i w wygaszaniu, zapisując wersję VDC.
Na czas pomiaru program wyłącza obraz i sprite’y VIC-II, aby uniknąć kradzieży
cykli. Przywraca odczytane D011/D015, lecz bit 7 odczytu D011 zawiera bieżący
raster, więc wysoki bit przerwania rastrowego może wymagać odtworzenia.
Uruchamiaj próbę na nieużywanej maszynie po zapisaniu pracy.

Test `BlockCyclesProbeMeasuresBothSleds` uruchamia PRG z lokalnymi ROM-ami
po ustawieniu `WPFAPP_C128_BLOCK_CYCLES_PROBE` na ścieżkę pliku. Pomiar
na fizycznym C128 pozostaje konieczny do kalibracji.

```powershell
$env:WPFAPP_C128_BLOCK_CYCLES_PROBE = (Resolve-Path vdc-block-cycles.prg).Path
$env:WPFAPP_C128_BLOCK_CYCLES_OUTPUT = 'C:\captures\emulator.txt'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.C128.Tests --filter FullyQualifiedName~BlockCyclesProbeMeasuresBothSleds
python tools/diagnostics/c128/compare_block_cycles.py C:\captures\hardware.txt C:\captures\emulator.txt
Remove-Item Env:\WPFAPP_C128_BLOCK_CYCLES_PROBE, Env:\WPFAPP_C128_BLOCK_CYCLES_OUTPUT
```

Porównanie podaje różnice dodatkowego opóźnienia dla każdej długości.
Kod wyjścia 1 oznacza różnice, a 2 nieprawidłowy lub niepełny zapis. Dwa przekroczenia
zakresu są oznaczane jako brak pomiaru.
