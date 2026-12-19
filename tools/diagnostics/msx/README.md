# Pomiar czasów V9938 w SCREEN 5–7

Programy `bin/CYCLE5.COM`, `CYCLE6.COM` i `CYCLE7.COM` są odmianami [cmdcycles autora bengalack](https://github.com/bengalack/cmdcycles), opartymi na rewizji `1dc31cc23389d7a2f93c43166ba73bdb5996faf4`. Zmieniono stałą trybu ekranu i nazwę pliku wynikowego. Kod źródłowy i programy udostępniono na licencji [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Oryginalny kod i opis pomiaru znajdują się w [repozytorium autora](https://github.com/bengalack/cmdcycles/tree/1dc31cc23389d7a2f93c43166ba73bdb5996faf4).

Uruchom w MSX-DOS na maszynie z V9938. Przykład dla SCREEN 5

```text
CYCLE5 -1 MSX2 > 5-1.MD
CYCLE5 -2 MSX2 > 5-2.MD
CYCLE5 -3 MSX2 > 5-3.MD
```

Powtórz dla `CYCLE6` i `CYCLE7`. Opcje `-1`, `-2`, `-3` oznaczają obraz ze sprite’ami, obraz bez sprite’ów i wygaszony obraz. Zapisz model VDP, PAL/NTSC, częstotliwość CPU i surowe raporty. Opcja `-g 8 8` generuje histogram jednego rozmiaru. Szczegóły synchronizacji i ograniczenia pomiaru opisuje [cmdcycles](https://github.com/bengalack/cmdcycles/blob/master/docs/measurement.md).

Odtworzenie programów wymaga źródeł cmdcycles i standardowego SDCC z `sdasz80` i `makebin`

```powershell
git clone https://github.com/bengalack/cmdcycles.git
git -C cmdcycles checkout 1dc31cc23389d7a2f93c43166ba73bdb5996faf4
python tools/diagnostics/msx/build_cmdcycles.py cmdcycles tools/diagnostics/msx/bin --sdcc-bin C:\SDCC\bin
```

Pliki COM są wynikami kompilacji i pozostają lokalne. Kompilację sprawdzono przy użyciu SDCC 4.6.0. Programów nie zweryfikowano na fizycznym MSX. Wyniki pomiarów sprzętowych pozostają do zebrania i porównania z emulatorem.

## Porównanie z emulatorem

Umieść dziewięć raportów w jednym katalogu jako `5-1.MD` do `7-3.MD`.
Test sprawdza oznaczenia V9938, trybu i warunku w nagłówkach. Porównuje różnicę
minimum czasu przy aktywnym i wygaszonym obrazie dla sześciu poleceń, wszystkich
rozmiarów 1–8 oraz obu ustawień sprite’ów. Pomija pomiary równe dolnej granicy
20 cykli. Próg diagnostyczny wynosi 12 cykli Z80.

```powershell
$env:WPFAPP_MSX_CMDCYCLES_DIR = "C:\captures\msx"
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Msx.Tests --filter FullyQualifiedName~CommandsTrackHardwareReportsForScreens5To7
Remove-Item Env:\WPFAPP_MSX_CMDCYCLES_DIR
```

Test jest pomijany bez ustawionej ścieżki. Pełne porównanie przegląda 228 faz
startu dla każdego przypadku i może potrwać kilka minut.

## Dostęp CPU do VRAM

Zbuduj próbę i uruchom ją w MSX-DOS przy standardowym zegarze Z80

```powershell
python tools/diagnostics/msx/build_cpu_sweep.py tools/diagnostics/msx/bin/CPUVDP.COM
```

```text
CPUVDP > HARDWARE.CSV
```

Próba zmienia tryb obrazu, blokuje przerwania i tymczasowo nadpisuje dwa bajty
pod adresem VDP `3000h` w obu układach banków. Przy normalnym zakończeniu
przywraca te bajty i zapisane rejestry. Uruchamiaj na nieużywanej maszynie.
Licznik adresu VRAM pozostaje zmieniony.

Każdy wiersz podaje SCREEN, maskę bitu 1 rejestru R8, liczbę NOP pomiędzy
dwoma zapisami `A5h`, przesunięcie fazy oraz dwa odczytane bajty. Faza jest
indeksem dodatkowego opóźnienia po wykryciu końca wygaszania pionowego.
Pętla odpytywania statusu i różnice zegarów mogą przesuwać rzeczywistą fazę
poziomą. Zachowaj model komputera, VDP, PAL/NTSC i ustawienia zegara.

Wynik emulatora można zapisać z testu

```powershell
$env:WPFAPP_MSX_CPU_SWEEP_COM = (Resolve-Path tools/diagnostics/msx/bin/CPUVDP.COM).Path
$env:WPFAPP_MSX_CPU_SWEEP_OUTPUT = "C:\captures\emulator.csv"
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Msx.Tests --filter FullyQualifiedName~CpuVramSweepTests
Remove-Item Env:\WPFAPP_MSX_CPU_SWEEP_COM, Env:\WPFAPP_MSX_CPU_SWEEP_OUTPUT
python tools/diagnostics/msx/compare_cpu_sweep.py HARDWARE.CSV C:\captures\emulator.csv
```

Porównanie wskazuje różne próbki. Przed korektą czasowania sprawdź zgodność
fazy synchronizacji i dodatkowe stany WAIT danego modelu. Test emulatora
sprawdza wykonanie programu i przywrócenie pamięci. Wyniki z fizycznego MSX
pozostają do zebrania.

## Publiczne raporty cmdcycles dla SCREEN 8

Test `CommandsTrackScreen8HardwareReports` porównuje pełne tabele sześciu poleceń
dla Philipsa NMS-8245 i Sony HB-F1XD z [raportami sprzętowymi](../../../tests/Emulation/WpfApp4.Emu.Machines.Msx.Tests/Fixtures/Cmdcycles/README.md).
Sprawdza różnicę między aktywnym a wygaszonym obrazem, pomijając wartości
ograniczone do minimum 20 cykli. Próg wynosi 12 cykli Z80. Raporty SCREEN 5–7
pozostają potrzebne do osobnej weryfikacji tych trybów.

## Próba równoległych operacji w SCREEN 5

Test `CmdTimingsRomTests` uruchamia [cmd_timings](https://github.com/bengalack/cmd_timings/tree/8ce81917abbaf9cac4c3601d173a8423affd75ac) (MIT),
ustawia F2 i strzałkę w prawo, a następnie śledzi zmiany koloru obramowania i stan
polecenia VDP. Sprawdza kolejność CPU → polecenie VDP → bezczynność i przybliżony
czas końcowy polecenia. [Fotografia FS-A1](https://github.com/bengalack/cmd_timings/blob/8ce81917abbaf9cac4c3601d173a8423affd75ac/project/img/Panasonic_FS-A1-SCR5_CMD_CPU.JPEG)
pokazuje około pięciu wierszy siatki po osiem linii białego obramowania po zapisie
CPU. Przedział 32–48 linii uwzględnia perspektywę zdjęcia i zmienność klatek.
Dokładniejsze porównanie wymaga zsynchronizowanego zapisu ze sprzętu.

Pobierz ROM `project/Debug/bin/cmd_cpu.rom` z podanej rewizji jako
`msx-cmd-cpu.rom` oraz pliki `cbios_main_msx2.rom`, `cbios_logo_msx2.rom`,
`cbios_sub.rom` z [C-BIOS](https://github.com/joskwanten/msx_rs/tree/923dcf155823e992d461163454a6dd6d931a2f83/assets)
do jednego katalogu. Pliki pozostają lokalne.

```powershell
$env:WPFAPP_MSX_CMD_TIMINGS_DIR = 'C:\captures\msx-roms'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Msx.Tests --filter FullyQualifiedName~CmdTimingsRomTests
Remove-Item Env:\WPFAPP_MSX_CMD_TIMINGS_DIR
```

## Publiczne pomiary VATT

[Baza VATT](https://docs.google.com/spreadsheets/d/16uGdJ7JT1MWZ4qQLUDrGk1Wfw3w_EbaMpoS_fxeSJuI/edit)
zawiera wyniki bezpośrednich zapisów VRAM. Test `VattHardwareTimingTests`
porównuje progi bezbłędnych zapisów dla Sony HB-F1XD z V9938, 60 Hz,
bez dodatkowych stanów WAIT. Obejmuje tryby tekstowe, znakowe i SCREEN 5–8,
z obrazem i sprite’ami włączonymi lub wyłączonymi.

```powershell
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Msx.Tests --filter FullyQualifiedName~VattHardwareTimingTests
```

Test odtwarza odstępy zapisów w modelu VDP i sprawdza utratę danych w 228 fazach
poziomych. Porównuje klasyfikację bezpieczny/niebezpieczny z VATT 0.6.
Nie odtwarza dokładnych odsetków błędów ani przebiegów magistrali.
Opóźnienie bufora w trybach znakowych jest przybliżeniem dopasowanym do progów.

## Ślady magistrali V9938

Test `V9938BusCaptureTests` porównuje odstępy zapisów HMMV w SCREEN 5
z [pomiarami analizatora logicznego](https://github.com/m9710797/vdp-timing-measurements/tree/1193f9adce75ca114e71199d8ca583a8508081ba/part2/5.slots).
Wykorzystuje odstępy 48, 64 i 64 zegarów VDP dla obrazu wyłączonego,
obrazu bez sprite’ów i obrazu ze sprite’ami. Porównanie pomija wygaszanie
poziome i uwzględnia rozdzielczość sześciu zegarów na takt Z80.
Pozostałe tryby wymagają osobnego porównania.

Ten sam zestaw testów porównuje stosunek zapisów HMMV, HMMM, YMMM, LMMM
i LMMV do dostępów CPU ze śladami `wrCpu-1` i `rdCpu-1`. Model wykonuje dostęp CPU
co 12 taktów Z80 przez 100 linii. Próg 15% uwzględnia przybliżony rytm CPU
i różne fazy przechwycenia. Test obejmuje konkurencję odczytów i zapisów
w SCREEN 5. Brakujący ślad LMMV z odczytem CPU bez sprite’ów pominięto.

Testy stosują też czasy SCREEN 5 do SCREEN 6 i 7, sprawdzając założenie
wspólnego harmonogramu slotów bitmapowych. Osobny test porównuje adresy
pobrań obrazu z fizycznymi śladami `screen6sprites.txt` i `screen7sprites.txt`
oraz sprawdza dekodowanie pikseli. Ślady te nie zawierają czasów poleceń CPU
i VDP w SCREEN 6/7.

## Arbitraż CPU i polecenia VDP

Test `CpuWriteUsesBitmapSlotAndCompetesWithCommand` sprawdza pierwszeństwo
zapisu CPU w SCREEN 5–8 oraz wpływ zapisów co 12 taktów Z80 na HMMV.
Pozycje slotów i wspólną siatkę trybów bitmapowych opisują
[pomiary V9938](https://openmsx.org/vdp-vram-timing/vdp-timing.html#cpu-and-command-reads-writes).
Test sprawdza model względem opisanej reguły. Dokładna przepustowość przy ciągłym
obciążeniu nadal wymaga porównania z pomiarem sprzętowym.
