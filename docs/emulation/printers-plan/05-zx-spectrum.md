# 5. ZX Spectrum: ZX Printer

Zależy od: [etap 0](00-fundament.md) (rdzeń przechwytywania i podgląd). Rozmiar: duży. **To inny rodzaj urządzenia niż w pozostałych komputerach.**

## Cel i zakres

`LPRINT`, `LLIST` i `COPY` w BASIC-u Spectruma mają drukować na emulowanej drukarce **ZX Printer** (termiczna, 32 znaki w wierszu, 256 punktów w poziomie), z podglądem i eksportem. Zakres: **faza A**, czyli sam ZX Printer. **Faza B** (drukarka równoległa lub szeregowa przez Interface 1) jest poza tym planem, bo emulacja Interface 1 nie ma dziś portu RS-232 (w `ZxInterface1` brak obsługi portu szeregowego); wymaga osobnej decyzji i osobnego planu.

## Dlaczego to jest inne

ZX Printer **nie przyjmuje znaków ani poleceń**. ROM Spectruma składa wiersz znaków w buforze (8 rzędów punktów na wiersz tekstu, albo wiersze ekranu przy `COPY`) i sam steruje głowicą przez port, punkt po punkcie, z zachowaniem czasu (silnik, synchronizacja z krawędzią papieru, taktowanie punktów). Dlatego:

- Nie używamy interpretera FX-80 ani filtrów z etapu 0. Wynikiem jest **raster punktów**, który trafia wprost do strony PNG (`PageBitmap`), bez etapu „znaki → punkty”.
- Urządzenie musi być **maszyną stanów zależną od czasu** (`Advance(cycles)`): odpowiada na `IN` zgodnie z położeniem „papieru”, a jego zachowanie wpływa na pętlę ROM-u.
- „Surowe dane” w eksporcie to nie `.prn`, tylko punkty (opis w decyzjach).

## Stan w kodzie

- `ZxBus.In/Out` ma łańcuch przechwytywania: Spectranet i Beta Disk (`TryRead/TryWrite`), Kempston (dekodowanie luźne po A5), Interface 1 (`TryRead/TryWrite`), AY, ULA. Port ZX Printera to `FBh` (A2 = 0, A0 = 1, A1 = 1): **nie koliduje** z ULA (A0 = 0), stronicowaniem 128K (`7FFDh`, A1 = 0) ani z Kempstonem (A5 = 0 musi być niskie, a w `FBh` A5 = 1).
- `ZxBus.Advance(cycles)` zasila ULA, taśmę, klawiaturę, AY i Spectranet: urządzenie czasowe dopinamy tak samo.
- Modele (`ZxSpectrumModel`): 16K, 48K, +, 128K, +2, +2A, Pentagon, Timex TC2048, TS2068. Rozszerzenia: `kempston`, `melodik`, `interface1`, `zxnet`, `spectranet` (Spectranet wyklucza Interface 1).
- Lokalne ROM-y: `roms/zxspectrum/` (m.in. `zx-spectrum.rom` 48K, `zx-spectrum128.rom`, `+2`, `+3`, Pentagon, Timex). Testy: `tests/Modules/WpfApp4.Modules.ZxSpectrum.Tests`.

## Sprzęt i protokół

Port i rutyny drukowania sprawdzono w instrukcji ZX Printera i w lokalnym ROM-ie 48K. ROM `roms/zxspectrum/zx-spectrum.rom` ma SHA-256 `D55DAA439B673B0E3F5897F99AC37ECB45F974D1862B4DADB85DEC34AF99CB42` (plik lokalny, nie dodawać do gita).

| Sygnał | Ustalenie |
|---|---|
| Dekodowanie portu | Drukarka wybiera port, gdy A2 jest niskie; pozostałe linie adresowe są ignorowane. ROM używa `FBh`. To nakłada się na niektóre aliasy portów ULA; nie należy zakładać, że wszystkie adresy ULA i drukarki są rozłączne. |
| `OUT`: D2 | 1 zatrzymuje silnik, 0 uruchamia. |
| `OUT`: D1 | 1 wybiera wolny bieg, o ile D2 nie zatrzymuje silnika. |
| `OUT`: D7 | zasila rylec. Każdy zapis kasuje zatrzaśnięte sygnały D0 i D7 z wejścia. |
| `IN`: D6 | 0 oznacza podłączoną drukarkę, 1 jej brak. |
| `IN`: D0 | impuls enkodera; sygnał pozostaje zatrzaśnięty do następnego `OUT`. |
| `IN`: D7 | rylec dotyka papieru; sygnał jest zatrzaśnięty do następnego `OUT`. Przy włączonym zasilaniu rylca D7 może być wysoki także między skanami. |
| Taktowanie | Instrukcja podaje około 60 µs między impulsami przy pełnej prędkości (około 210 T-stanów Z80 3,5 MHz). Podaje 32 ms kontaktu i 16 ms przerwy dla każdego rylca. Dokładnego tempa wolnego biegu nie ustalono. |

W ROM-ie 48K `COPY` zaczyna się pod `0EACh`; wykonuje 176 linii rastrowych. `COPY-BUFF` pod `0ECDh` wysyła osiem rzędów bufora drukarki od `5B00h`, a `COPY-LINE` pod `0EF4h` jest wspólne dla `LPRINT` i `COPY`. Kod sprawdza obecność przez `IN FBh` pod `0F0Ch`, czeka na sygnał styku, a następnie pod `0F1Eh` czeka na enkoder przed wysłaniem każdego punktu. Przy braku drukarki D6=1, instrukcja `ADD A,A` ustawia znak i `RET M` natychmiast wychodzi z `COPY-LINE`.

Kompatybilność modeli 128K/+2/+2A, Pentagonu i Timexa nie została jeszcze sprawdzona w ich ROM-ach. Do tej weryfikacji funkcja pozostaje dostępna tylko na 16K, 48K i Spectrum+.

Źródła: [ZX Printer Instructions, s. 4](https://worldofspectrum.net/pub/sinclair/hardware-info/z/ZXPrinter_Instructions.pdf#page=4), [Complete Spectrum ROM Disassembly, sekcje COPY i COPY-LINE](https://k1.spdns.de/Vintage/Sinclair/82/Sinclair%20ZX%20Spectrum/ROMs/zx82%20Standard%20Rom/The%20Complete%20Spectrum%20ROM%20Disassembly.pdf#page=54). Odczyt adresów i bajtów zweryfikowano również bezpośrednio w podanym lokalnym ROM-ie.

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Opcjonalna czy zawsze | Opcjonalna: rozszerzenie `zxprinter` (ZX ma własną listę urządzeń, nie `printer-*`); jedna drukarka, brak wyboru profilu |
| Gdzie żyje urządzenie | `ZxPrinter` w `WpfApp4.Emu.Machines.ZxSpectrum`, podłączane w `ZxBus` obok Spectranetu, z `Advance` |
| Format strony | Ciągły papier 256 punktów szerokości; podgląd/PNG dzieli co 528 punktów (66 wierszy tekstu), ostatnia strona może być krótsza |
| Surowe dane eksportu | PBM P4 (`.pbm`), pełne i bieżące niepełne wiersze |
| Modele | 16K, 48K, +: tak. Pozostałe pozostają bez rozszerzenia do czasu weryfikacji ich ROM-ów |
| Wygląd | Szary papier termiczny i ciemne punkty |

## Checklista

### A. Weryfikacja sprzętu
- [x] Spisać protokół portu `FBh` z dokumentacji i z ROM-u 48K (`COPY-BUFF`, `COPY-LINE`); zapisać adresy w ROM-ie.
- [x] Ustalić model czasu: pełna prędkość ~210 T-stanów/impuls, styk 32 ms z 48 ms obrotu; wolny bieg jest przybliżony (×2), brak drukarki zgłasza D6=1.
- [x] Sprawdzono ograniczenie modelu: rozszerzenie jest dostępne tylko dla Spectrum 16K/48K/+; 128K, +2, +2A, Pentagon i Timex pozostają wyłączone do czasu weryfikacji ich ROM-ów.

### B. Testy (czerwone)
- [x] Test `ZxPrinter` jako maszyny stanów: impuls enkodera z odpowiednim taktem zapisuje punkt; zapis bez zasilenia rylca przesuwa papier bez zaczernienia.
- [x] Surowy raster: znane wejście daje znany wiersz bitowy i prawidłowy nagłówek PBM.
- [x] `ZxBus`: `OUT/IN FBh` kierowane do drukarki tylko przy A2=0; test obecności, alias A2=1 i niepodłączonej drukarki.
- [x] ROM 48K: `LPRINT "HI"` wyprowadza dokładnie 2048 punktów / 8 wierszy, zgodnych bajt po bajcie z glifami `H` i `I` z fontu w ROM-ie. `COPY` z ROM-u daje 176 pełnych wierszy rastrowych; po nich ROM zostawia do 255 punktów rozpoczętego, niepełnego wiersza.
- [x] Test czasu: ROM kończy `LPRINT` i emituje 2048 punktów w limicie 600 klatek; `COPY` emituje 176 pełnych linii w tym samym limicie.

### C. Emulacja
- [x] `ZxPrinter` (maszyna stanów, `Advance`), porty w `ZxBus`, wpis w `Devices` (`zxprinter`), `Reset` zeruje stan bieżący.
- [x] Zapis stanu maszyny: urządzenie nie jest zapisywane; wczytanie stanu zatrzymuje drukarkę i porzuca niepełny wiersz, zachowuje ukończone wiersze z rolki.

### D. Sesja i widok
- [x] `ZxSpectrumEmulatorSession` (częściowa klasa `…Printer.cs` jak `…Spectranet.cs`): podłączanie przy każdym budowaniu maszyny (model, ROM, Interface 1); drukarka przeżywa przebudowę.
- [x] `ZxSpectrumViewModel`: `IEmulatorPrinterController`, jednostka statusu `dots`, `Printout`, rozszerzenie `zxprinter` w `Expansions` i `CopyExpansionIds`.
- [x] `ZxSpectrumView.xaml`: pasek „Monitor / Wydruk”, podgląd, karta drukarki (jedno pole wyboru „ZX Printer”, bez listy profili).
- [x] Test modelu widoku: interfejs/stan drukarki, dostępność zależna od modelu i zachowanie podłączenia po przebudowie.

### E. MCP i dokumentacja
- [x] Opis `emulator_control` (`zxprinter`), `McpServerTests`, `printers.md`, `machines-roadmap.md`, todo `zxspectrum`; `scripts/emulation-checklist.ps1 validate`.

### F. Test w aplikacji (MCP)
- [x] Na tymczasowym `zxspectrum-4` w profilu 48K ROM wykonał `COPY`; po umieszczeniu piksela w `$4000` drukarka zgłosiła 45 077 punktów, a eksport PNG 256×177 i PDF zawierały niepapierowy piksel. Podgląd wydruku był dostępny. Kopię usunięto, a ustawienia użytkownika przywrócono ze zrzutu sprzed próby.
- [x] Aplikacyjny `LPRINT` potwierdzony przez MCP: `Ctrl+LeftShift` wprowadził ROM w Extended mode, potem `send_text` z `c "HI"` wydrukował dokładnie 2048 punktów. `printer_save` zapisał PNG 256×8; karta „Wydruk” pokazała stronę 1/1 i widoczny obraz. Test ujawnił, że bridge wymaga osobnego zdarzenia klawisza Shift, więc `ZxKeyboardBehavior` mapuje `Ctrl+Left/RightShift` i `Shift+Left/RightCtrl` na oba shifty Spectrum.

### G. Odbiór
- [x] Implementacja, testy i dokumentacja spełniają checklistę definicji ukończenia z [README](README.md); commit `c744029 feat(zxspectrum): emulate the ZX Printer`.

## Faza B (poza tym planem): drukarka przez Interface 1

Wymaga portu RS-232 i kanału `t`/`b` w `ZxInterface1`, którego dziś nie ma. Zanim powstanie plan: zdecydować, czy dodawać RS-232 do emulacji Interface 1 (to samo urządzenie dałoby też modem i BBS jak na innych komputerach).

## Ryzyka i ograniczenia do opisania

- Wolny bieg jest przybliżony (×2); nie porównano wyjścia z fizyczną drukarką ani referencyjnym emulatorem.
- Wykonanie `LPRINT` i `COPY` potwierdzono z ROM-em 48K. ROM 128K i pozostałe warianty nie są jeszcze zweryfikowane i drukarka jest na nich wyłączona.
- Wydruk to obraz punktów, więc eksport PDF jest rastrem w skali 1:1 dla 32 znaków (256 punktów); dobrać DPI strony, żeby nie był mikroskopijny.
