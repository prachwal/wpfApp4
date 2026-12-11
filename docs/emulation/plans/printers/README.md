# Plan: drukarki w pozostałych komputerach

Plan wykonawczy do [printers.md](../../printers.md). Opisuje, jak dodać drukarkę do komputerów, które jej jeszcze nie mają, w kolejności z uzgodnienia. Każdy komputer ma własny plik z checklistą; ten plik trzyma kolejność, zasady wspólne i definicję ukończenia.

## Stan wyjściowy

| Komputer | Drukarka | Podgląd i eksport |
|---|---|---|
| C64, VIC-20, Plus/4, C16, C116 | tak, magistrala IEC (urządzenie 4 i 6) | tak |
| Kaypro II / 4 | tak, Centronics, zawsze podłączona | tak |
| ZX Spectrum 16K / 48K / + | tak, opcjonalna ZX Printer (raster przez port `FBh`) | tak |
| CP/M, TRS-80, Amstrad CPC, MSX, Atari 800/XL, PET | **nie** | — |
| Apple I, konsola 6502 | nie planujemy (patrz niżej) | — |

Gotowe elementy, z których korzystamy (nie piszemy ich od nowa): interpretery drukarek i raster PNG (`WpfApp4.Emu.Devices.Printers`), podgląd w karcie obok monitora, eksport PNG/PDF/surowe bajty, pełny ekran (`PrintoutPreviewViewModel`, `PrintoutExporter`), kontrakt MCP (`IEmulatorPrinterController`, rozszerzenia `printer-*`, akcje `printer_save` i `printer_clear`).

## Kolejność i uzasadnienie

| # | Plik | Komputer | Dlaczego tu | Główne ryzyko |
|---|---|---|---|---|
| 0 | [00-fundament.md](00-fundament.md) | — | trzy kopie tego samego kodu (C64, Commodore, Kaypro) staną się sześcioma; trzeba to uporządkować najpierw | refaktor nie może zmienić zachowania istniejących drukarek |
| 1 | [01-cpm.md](01-cpm.md) | CP/M | BDOS ma jedną funkcję (5) do podłączenia, a ogromna liczba programów drukuje | niskie |
| 2 | [02-trs80.md](02-trs80.md) | TRS-80 Model I | jeden bajtowy port w pamięci (`$37E8`) | nakładanie się na okno interfejsu rozszerzeń `$37E0-$37EF` |
| 3 | [03-amstrad-cpc.md](03-amstrad-cpc.md) | Amstrad CPC | nowy kod tylko w warstwie portów | poprawny strob i gotowość (lekcja Kaypro: sprawdzić w ROM-ie) |
| 4 | [04-msx.md](04-msx.md) | MSX1 | jak CPC: porty `90h`/`91h` | j.w.; lokalne ROM-y MSX to C-BIOS i oryginalne BIOS-y, które mogą różnić się obsługą drukarki |
| 5 | [05-zx-spectrum.md](05-zx-spectrum.md) | ZX Spectrum | **inny rodzaj urządzenia**: ZX Printer rysuje punkty, nie przyjmuje znaków | zależność od czasu, osobny raster |
| 6 | [06-atari800.md](06-atari800.md) | Atari 800/XL | protokół SIO i konflikt z FujiNet (urządzenie `$40`) | interakcja z istniejącą emulacją SIO |
| 7 | [07-pet.md](07-pet.md) | PET, SuperPET | magistrala IEEE-488 zamiast IEC; kod sesji zakłada IEC | uogólnienie sesji bez psucia VIC-20 i Plus/4 |

Komputery 1-4 są zbliżone: strumień bajtów ASCII, urządzenie bajtowe, drukarka Epson-podobna. Komputery 5-7 wymagają osobnego zachowania i dlatego są na końcu.

**Nie planujemy:** **Apple I** (miał tylko terminal przez PIA; drukarkę dokładano własnymi kartami, więc nie ma jednego wzorca do odtworzenia) i **konsoli 6502** (to środowisko testowe, a nie komputer). Gdy Apple I dostanie karty rozszerzeń, dopisać osobny plik.

## Zasady wspólne dla wszystkich komputerów

1. **Najpierw sprawdzić sprzęt w oryginalnym ROM-ie.** Kaypro pokazał, dlaczego: bity portu drukarki (strob, gotowość) w istniejącym kodzie były błędne, a wyszło to dopiero przy prawdziwym `PIP LST:=`. Przed napisaniem kodu zdeasemblować rutynę drukarki ROM-u, spisać port, bit gotowości, polaryzację strobu i kolejność operacji, i zapisać to w pliku komputera jako źródło (adres w ROM-ie). Dane „z pamięci” w planach są oznaczone **[do weryfikacji]**.
2. **TDD.** Test, który nie przechodzi, potem kod. Dla każdej zmiany zachowania pokazać czerwony wynik (a dla poprawek istniejących błędów mutację dowodzącą, że test je wykrywa).
3. **Test na prawdziwym oprogramowaniu** tam, gdzie lokalny ROM istnieje (`roms/<maszyna>/`, nigdy w repozytorium; testy pomijają się z czytelnym powodem, gdy ROM-u brak). Gdzie ROM-u nie ma (CP/M), test na krótkim programie napisanym w teście.
4. **Test w działającej aplikacji przez MCP** na tymczasowej kopii maszyny: dodać, sprawdzić, usunąć kopię, zamknąć aplikację i porównać ustawienia użytkownika z kopią sprzed testu (stan okna też).
5. **Dokumentacja i checklista emulatorów w tej samej zmianie** (reguła projektu): `docs/emulation/printers.md`, wiersz komputera w `machines-roadmap.md`, wpis w `platformSpecificTodo` w `machine-capabilities-checklist.json` i `pwsh -File scripts/emulation-checklist.ps1 validate`. Nie dodawać nowej możliwości do JSON-a; opisać w todo.
6. **Weryfikacja:** build 0 ostrzeżeń i 0 błędów (`dotnet build WpfApp4.slnx --nologo -v minimal`), testy dotkniętych projektów, a przed zamknięciem całego etapu pełny przebieg (`dotnet test WpfApp4.slnx --no-build`, kilka minut; uruchamiać w tle).
7. **Napisy interfejsu** tylko w `Strings.resx` i `Strings.pl.resx` (klucze `Emulator_Printer*`, `Kaypro_Printer*` i `Printout_*` już są i można je współdzielić); żadnych tekstów w XAML ani modelach widoku.
8. **Bez ROM-ów w git.** Przykłady wejściowe tylko autorskie i małe.
9. **Jeden commit na komputer**, w formie `feat(<maszyna>): ...` z linią `Co-Authored-By` zgodnie z konwencją repozytorium; refaktor fundamentu w osobnym commicie przed pierwszym komputerem. Nie wypychać na serwer bez prośby.
10. **Plan WiC64/RR-Net** (`../2026-12-01-c64-wic64-rr-net-plan.md`) nie należy do tej pracy i nie wchodzi do commitów.

## Definicja ukończenia komputera (wspólna)

Komputer jest ukończony, gdy **wszystkie** punkty są spełnione i udokumentowane w jego pliku:

- [ ] Port/urządzenie sprzętowe zgodne ze źródłem (ROM lub dokumentacja), z adresem źródła w komentarzu lub dokumencie.
- [ ] Testy jednostkowe urządzenia i magistrali; test na prawdziwym ROM-ie (albo jawne uzasadnienie braku).
- [ ] Sesja: stan, wybór drukarki, `RenderPrintout`, `RawPrintout`, `SavePrintout`, `ClearPrintout`; drukarka przeżywa przebudowę maszyny (zmiana modelu, reset).
- [ ] Widok: panel wyboru drukarki, pasek „Monitor | Wydruk”, podgląd, eksport, pełny ekran.
- [ ] MCP: rozszerzenia `printer-*` (jeśli drukarka jest opcjonalna), pole `printer` w statusie, `printer_save` i `printer_clear`; opis narzędzia i test `McpServerTests` zaktualizowane.
- [ ] Zapamiętanie drukarki z kafelkiem maszyny (`IEmulatorCopyExpansions`), jeśli jest opcjonalna.
- [ ] Zapis stanu maszyny: zachowanie opisane (wydruku nie zapisujemy) i spójne z resztą.
- [ ] Test w aplikacji przez MCP, sprzątanie, ustawienia użytkownika bez zmian.
- [ ] Dokumentacja i checklista zaktualizowane, `validate` przechodzi.
- [ ] Build 0/0, testy dotkniętych projektów zielone; commit.

## Decyzje otwarte (do rozstrzygnięcia przed odpowiednim etapem)

| Decyzja | Rekomendacja | Dotyczy |
|---|---|---|
| Czy drukarka jest opcjonalna (rozszerzenie `printer-*`) czy zawsze podłączona jak w Kaypro? | Opcjonalna wszędzie poza Kaypro: bez drukarki programy dostają „zajęta/brak”, jak na prawdziwym sprzęcie bez drukarki | 1-7 |
| Domyślny profil renderowania | FX-80 dla wszystkich z portem Centronics (CP/M, TRS-80, CPC, MSX); MPS-801 dla PET (przybliżenie 4022) | 1-4, 7 |
| Czy dodać profil „zwykły tekst” (kolumny stałe, bez sekwencji ESC) | Nie na razie; FX-80 renderuje zwykły tekst | 1-4 |
| Kto zamienia znaczniki końca linii (CR → CR LF, ATASCII `$9B`) | Filtr wejściowy przed interpreterem (etap 0), bo to cecha komputera, a nie drukarki | 2, 5, 6 |
