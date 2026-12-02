# 1. CP/M: drukarka przez BDOS

Zależy od: [etap 0](00-fundament.md). Rozmiar: mały. To najprostszy komputer z listy.

## Cel i zakres

Programy CP/M, które drukują (`PIP LST:=plik`, `STAT`, asembler z listingiem, `Ctrl+P`), mają wysyłać bajty na emulowaną drukarkę, a wynik ma być widoczny w podglądzie i do wyeksportowania. Zakres: **funkcje BDOS drukarki** oraz echo konsoli na drukarkę po `Ctrl+P`. Poza zakresem: BIOS CP/M (to jest „CP/M-lite” z BDOS udawanym w pułapce), przekierowanie przez IOBYTE, tryb `LST:` jako urządzenie logiczne.

## Stan w kodzie

- `CpmBdos.HandleCall` ma `case 4: case 5: break; // punch and printer are not connected`. Funkcja **5** (List Output, znak w `E`) jest dziś ignorowana; funkcja **4** (Punch Output) też.
- `CpmMachine.Create(...)` dostaje wywołania zwrotne `consoleOut`, `consoleIn` i katalog napędu; BDOS jest pod `$F000` jako pułapka (`machine.Traps.Add`). Nowe wywołanie zwrotne `listOut` dochodzi tak samo jak `consoleOut`.
- Moduł: `CpmEmulatorSession` (`IRasterMachineSession`), `CpmViewModel : RasterMachineViewModel, IEmulatorProgramController, IEmulatorExpansionController`. Widok to wspólny `RasterMachineView` z szablonem `CpmTemplates.xaml`, więc pasek „Monitor / Wydruk” pojawi się sam po nadpisaniu `Printout`.
- Testy: `tests/Emulation/WpfApp4.Emu.Machines.Cpm.Tests` (`CpmMachineTests`, `ExerciserTests`), `tests/Modules/WpfApp4.Modules.Cpm.Tests`.
- W `roms/cpm/` są tylko programy testowe (`zexdoc.com`, `DIAG8080.COM`), bez systemu CP/M. Test na „prawdziwym oprogramowaniu” to więc program `.COM` zbudowany w teście.

## Sprzęt i protokół

| Fakt | Źródło |
|---|---|
| BDOS 5: wyślij znak z `E` na `LST:` | podręcznik CP/M 2.2 (BDOS function 5), **[do weryfikacji]** w tekście podręcznika |
| BDOS 4: Punch Output (znak w `E`) | j.w.; **zostaje no-op**, nie planujemy dziurkarki |
| `Ctrl+P` przy odczycie z konsoli przełącza echo wyjścia konsoli na drukarkę (BDOS 1, 2, 9, 10 powielają znaki na `LST:`) | podręcznik CP/M 2.2, sekcja o `Ctrl+P`; **[do weryfikacji]** które funkcje echo obejmuje |
| Drukarka zawsze gotowa (BDOS 5 nie ma wartości zwracanej o gotowości) | CP/M 2.2 |
| Wydruk to ASCII, końce linii CR LF, FF = nowa strona | zwyczaj; interpreter FX-80 rozumie CR, LF i FF |

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Drukarka opcjonalna czy zawsze? | Opcjonalna (`printer-fx80`, `printer-fx100`): bez drukarki funkcja 5 odrzuca znak, jak dziś, więc nic się nie zmienia dla istniejących programów |
| Domyślny profil | FX-80 (listy są szerokości 80); FX-100 do szerokich |
| Echo `Ctrl+P` | Tak, w zakresie: bez niego `DIR` nie da się wydrukować tak, jak robiono to w CP/M |
| `Ctrl+P` bez drukarki | Przełącznik się przełącza, ale bajty są odrzucane (jak w prawdziwym CP/M bez drukarki: wisiałby; w emulacji nie ma zawieszania) |

## Checklista

### A. Testy (czerwone)
- [x] `CpmMachineTests`: program `.COM` zbudowany w teście przy podłączonym odbiorniku listy dostarcza `'A'`; bez odbiornika nic nie dostarcza i program się kończy.
- [x] Test `Ctrl+P`: odczyt `0x10` z konsoli przełącza echo; kolejne znaki konsoli trafiają na listę; drugi `Ctrl+P` wyłącza.
- [x] Test: funkcja 4 (punch) nadal nie robi nic i nie trafia na listę.
- [x] Limit przechwytywania 4 MiB i `Overflowed` są sprawdzane przez współdzielone `PrintCaptureTests`; BDOS przekazuje każdy bajt do tego samego hosta.

### B. Emulacja
- [x] `CpmMachine.Create` dostaje opcjonalny `Action<byte>? listOut`; `CpmBdos` wywołuje go w funkcji 5 i w echu `Ctrl+P`.
- [x] Stan echa `Ctrl+P` jest częścią `Reset` BDOS-a (po resecie wyłączone).
- [x] Zapis stanu CP/M v2 zawiera echo `Ctrl+P`; stare zapisy v1 bez tego pola wczytują się z echem wyłączonym.

### C. Sesja (`CpmEmulatorSession`)
- [x] `PrinterHost`: `SetPrinter(id)`, status, `RenderPrintout`, `RawPrintout`, `SavePrintout`, `ClearPrintout`.
- [x] Odbiornik listy podpięty przy każdym budowaniu maszyny (`Create` po zmianie profilu CPU 8080/Z80 itd.); drukarka przeżywa przebudowę i wczytanie stanu.

### D. Model widoku i widok
- [x] `CpmViewModel`: `IEmulatorPrinterController`, nadpisanie `Printout`, rozszerzenia `printer-*` w `Expansions` i `CopyExpansionIds` obok istniejących.
- [x] Wspólny `RasterMachineView` wstawia `PrinterCard` w panelu bocznym, gdy `CpmViewModel.PrinterPanel` jest dostępny.
- [x] Test modelu widoku: lista rozszerzeń, wybór i odłączenie drukarki; karta „Wydruk” dostępna tylko z drukarką.

### E. MCP i dokumentacja
- [x] Opis `emulator_control` i `McpServerTests` obejmują `cpm` oraz profile Centronics.
- [x] `printers.md`: sekcja „CP/M”; `machines-roadmap.md` (wiersz CP/M); `platformSpecificTodo` komputera `cpm` w JSON-ie; `validate`.
- [x] Komentarz w `CpmBdos` rozdziela niepodłączony Punch Output od obsługiwanej drukarki.

### F. Test w aplikacji (MCP)
- [x] Tymczasowa kopia `cpm`: podłączono `printer-fx80`, uruchomiono tymczasowy `.COM` przez `program_load`; status pokazał 4 bajty, karta „Wydruk” pokazała stronę 1/1, MCP zapisał PNG i widok wyeksportował PDF.
- [x] Usunięto kopię oraz pliki testowe i zamknięto aplikację; ustawienia po sprzątaniu zawierają te same kafelki co przed dodaniem CP/M.

### G. Odbiór
- [x] Wspólna definicja ukończenia z [README](README.md) spełniona; commit `feat(cpm): print through the BDOS list functions`.

## Ryzyka i ograniczenia do opisania

- To jest „CP/M-lite”: programy wywołujące BIOS bezpośrednio (`LIST` przez tablicę skoków pod adresem 1) nie trafią do drukarki, bo BIOS nie istnieje. Zapisać to w dokumentacji.
- IOBYTE nie przekierowuje `LST:`; funkcja 5 zawsze idzie do drukarki, jeśli jest podłączona.
