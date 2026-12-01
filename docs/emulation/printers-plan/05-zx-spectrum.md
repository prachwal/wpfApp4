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

## Sprzęt i protokół (**wszystko [do weryfikacji]**: źródła Sinclaira i zachowanie ROM-u)

Do ustalenia, z dokumentacji ZX Printera i deasemblacji ROM-u (`COPY` i `PRINT-OUT` przez kanał `P`; rutyna `COPY-BUFF` i `COPY-LINE`):

| Pytanie | Źródło |
|---|---|
| Znaczenie bitów portu `FBh` przy zapisie (silnik, szybkość, start) i odczycie (obecność, krawędź papieru, punkt) | dokumentacja ZX Printera; pętla w ROM-ie |
| Czas obrotu i taktowanie punktów (ile T-stanów na punkt, na wiersz) | j.w. i zachowanie ROM-u; zachowanie z emulatora Fuse wolno opisać **bez kopiowania kodu** (GPL) |
| Co zwraca `IN FBh` przy braku drukarki (ROM przerywa przez `BREAK` albo `Printer not ready`?) | ROM; test |
| Kanał `P` i bufor drukarki (`5B00h`) w modelach 128K: czy `LPRINT` działa tak samo | ROM 128/+2 (ROM 1 to 48K BASIC) |
| Czy ZX Printer jest zgodny z Pentagonem i Timexem | prawdopodobnie nie; wyłączyć w tych modelach, jeśli źródła potwierdzą |

**Zasada z Kaypro:** bez zdeasemblowanej rutyny wysyłającej wiersz i opisu protokołu nie zaczynać kodu. Wynik zapisać w tym pliku.

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Opcjonalna czy zawsze | Opcjonalna: rozszerzenie `zxprinter` (ZX ma własną listę urządzeń, nie `printer-*`); jedna drukarka, brak wyboru profilu |
| Gdzie żyje urządzenie | `ZxPrinter` w `WpfApp4.Emu.Machines.ZxSpectrum`, podłączane w `ZxBus` obok Spectranetu, z `Advance` |
| Format strony | Szerokość 256 punktów, wysokość rośnie z wierszami (papier ciągły); podział na strony tylko dla podglądu i eksportu (np. 66 wierszy tekstu lub stała liczba punktów), **zdecydować** i opisać |
| Surowe dane eksportu | Plik `.pbm`/surowy raster punktów albo brak eksportu surowego dla ZX (zdecydować; kontrakt wymaga `RawPrintout`) |
| Modele | 16K, 48K, +: tak. 128K, +2, +2A: po sprawdzeniu ROM-u. Pentagon, Timex: nie, chyba że źródło potwierdzi |
| Wygląd | Szary „papier termiczny” i ciemne punkty, a nie czerń na bieli (oddać charakter urządzenia); opcja, nie wymaganie |

## Checklista

### A. Weryfikacja sprzętu
- [ ] Spisać protokół portu `FBh` z dokumentacji i z ROM-u 48K (`COPY-BUFF`, `COPY-LINE`); zapisać adresy w ROM-ie.
- [ ] Ustalić model czasu (T-stany na punkt i na wiersz, zachowanie przy braku drukarki).
- [ ] Sprawdzić, które modele współdziałają (128K, +2, +2A, Pentagon, Timex).

### B. Testy (czerwone)
- [ ] `ZxPrinter` jako maszyna stanów: sekwencja zapisów `FBh` z poprawnym czasem daje oczekiwany wiersz punktów; zbyt wolna lub zbyt szybka sekwencja daje zachowanie opisane w dokumentacji (np. zgubienie punktów).
- [ ] Surowy raster: znane wejście daje znany wiersz bitowy.
- [ ] `ZxBus`: `OUT/IN FBh` kierowane do drukarki tylko gdy podłączona; reszta portów bez zmian (testy Kempston, 128K, Beta, Interface 1 bez zmian).
- [ ] Test na ROM-ie 48K: `LPRINT "HI"` daje na stronie punkty znaku `H` i `I` w pozycjach zgodnych z kształtem znaków ROM-u (porównać z bitmapą fontu ROM-u, nie ze zrzutem z innego emulatora). Drugi test: `COPY` daje raster ekranu 256x176.
- [ ] Test czasu: wydruk wiersza nie blokuje emulacji ponad opis; ROM kończy `LPRINT` w rozsądnej liczbie klatek.

### C. Emulacja
- [ ] `ZxPrinter` (maszyna stanów, `Advance`), porty w `ZxBus`, wpis w `Devices` (`zxprinter`), `Reset` zeruje stan.
- [ ] Zapis stanu maszyny: drukarka nie jest zapisywana; zapis i odczyt stanu przy podłączonej drukarce (zdecydować: odmowa jak przy Spectranecie czy cicha utrata wydruku; rekomendacja: wolno, drukarka wraca w stanie bezczynnym) i test.

### D. Sesja i widok
- [ ] `ZxSpectrumEmulatorSession` (częściowa klasa `…Printer.cs` jak `…Spectranet.cs`): podłączanie przy każdym budowaniu maszyny (model, ROM, Interface 1); drukarka przeżywa przebudowę, test mutacyjny.
- [ ] `ZxSpectrumViewModel`: `IEmulatorPrinterController` (`PrinterStatus` z liczbą wierszy zamiast bajtów, pole opisane w kontrakcie), `Printout`, rozszerzenie `zxprinter` w `Expansions` i `CopyExpansionIds`.
- [ ] `ZxSpectrumView.xaml`: pasek „Monitor / Wydruk”, podgląd, karta drukarki (jedno pole wyboru „ZX Printer”, bez listy profili).
- [ ] Testy modelu widoku.

### E. MCP i dokumentacja
- [ ] Opis `emulator_control` (rozszerzenie `zxprinter`), `McpServerTests`; `printers.md` (sekcja ZX Printer z opisem różnic), `machines-roadmap.md`, `platformSpecificTodo` komputera `zxspectrum`, `validate`.

### F. Test w aplikacji (MCP)
- [ ] Tymczasowa kopia `zxspectrum` 48K, `zxprinter`, `LPRINT "ZX PRINTS"` i `COPY`, karta „Wydruk”, `printer_save`, PDF; posprzątać, porównać ustawienia.

### G. Odbiór
- [ ] Definicja ukończenia z [README](README.md); commit `feat(zxspectrum): emulate the ZX Printer`.

## Faza B (poza tym planem): drukarka przez Interface 1

Wymaga portu RS-232 i kanału `t`/`b` w `ZxInterface1`, którego dziś nie ma. Zanim powstanie plan: zdecydować, czy dodawać RS-232 do emulacji Interface 1 (to samo urządzenie dałoby też modem i BBS jak na innych komputerach).

## Ryzyka i ograniczenia do opisania

- Najwięcej niewiadomych w całym planie: protokół i czas. Test na ROM-ie jest obowiązkowy, bo własne założenia już raz były błędne (Kaypro).
- Różne modele mają różne ROM-y; przetestować co najmniej 48K i jeden 128K.
- Wydruk to obraz punktów, więc eksport PDF jest rastrem w skali 1:1 dla 32 znaków (256 punktów); dobrać DPI strony, żeby nie był mikroskopijny.
