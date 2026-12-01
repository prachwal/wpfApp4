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
- [ ] `CpmMachineTests`: program `.COM` (`LD C,5 / LD E,'A' / CALL 5 / RET` zbudowany w teście) przy podłączonym odbiorniku listy dostarcza `'A'`; bez odbiornika nic nie dostarcza i program się kończy.
- [ ] Test `Ctrl+P`: odczyt `0x10` z konsoli przełącza echo; kolejne znaki konsoli trafiają na listę; drugi `Ctrl+P` wyłącza.
- [ ] Test: funkcja 4 (punch) nadal nie robi nic i nie trafia na listę.
- [ ] Test granicy: długie zadanie powyżej limitu 4 MiB jest ucinane i zgłaszane (`Overflowed`).

### B. Emulacja
- [ ] `CpmMachine.Create` dostaje opcjonalny `Action<byte>? listOut`; `CpmBdos` wywołuje go w funkcji 5 i w echu `Ctrl+P`.
- [ ] Stan echa `Ctrl+P` jest częścią `Reset` BDOS-a (po resecie wyłączone).
- [ ] Zapis stanu: `CpmSaveState` (rekord w `CpmEmulatorSession.cs`, `SaveStateVersion = 1`) dziś nie zna echa `Ctrl+P`. Zdecydować: dołączyć pole i podnieść wersję stanu (z obsługą starych zapisów), albo świadomie nie zapisywać echa i opisać, że po wczytaniu stanu jest wyłączone. Test zapisu i odczytu w obu przypadkach.

### C. Sesja (`CpmEmulatorSession`)
- [ ] `PrinterHost`: `SetPrinter(id)`, status, `RenderPrintout`, `RawPrintout`, `SavePrintout`, `ClearPrintout`.
- [ ] Odbiornik listy podpięty przy każdym budowaniu maszyny (`Create` po zmianie profilu CPU 8080/Z80 itd.); drukarka przeżywa przebudowę. Test mutacyjny jak w VIC-20.

### D. Model widoku i widok
- [ ] `CpmViewModel`: `IEmulatorPrinterController`, nadpisanie `Printout`, rozszerzenia `printer-*` w `Expansions` i `CopyExpansionIds` obok istniejących.
- [ ] `CpmTemplates.xaml`: `PrinterCard` w panelu bocznym.
- [ ] Test modelu widoku: lista rozszerzeń, wymiana drukarki, odłączenie, karta „Wydruk” dostępna tylko z drukarką.

### E. MCP i dokumentacja
- [ ] Opis `emulator_control` i `McpServerTests` obejmują `cpm`.
- [ ] `printers.md`: sekcja „CP/M”; `machines-roadmap.md` (wiersz CP/M); `platformSpecificTodo` komputera `cpm` w JSON-ie; `validate`.
- [ ] Komentarz w `CpmBdos` („punch and printer are not connected”) poprawiony.

### F. Test w aplikacji (MCP)
- [ ] Tymczasowa kopia `cpm`, podłączyć `printer-fx80`, uruchomić program `.COM` drukujący tekst (`program_load`), sprawdzić `printer.status.bytesReceived`, kartę „Wydruk”, `printer_save`; wyeksportować PDF.
- [ ] Usunąć kopię, zamknąć aplikację, porównać ustawienia z kopią sprzed testu.

### G. Odbiór
- [ ] Wspólna definicja ukończenia z [README](README.md) spełniona; commit `feat(cpm): print through the BDOS list functions`.

## Ryzyka i ograniczenia do opisania

- To jest „CP/M-lite”: programy wywołujące BIOS bezpośrednio (`LIST` przez tablicę skoków pod adresem 1) nie trafią do drukarki, bo BIOS nie istnieje. Zapisać to w dokumentacji.
- IOBYTE nie przekierowuje `LST:`; funkcja 5 zawsze idzie do drukarki, jeśli jest podłączona.
