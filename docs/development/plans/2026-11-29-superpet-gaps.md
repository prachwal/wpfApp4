# Uzupełnienie braków SuperPET: plan wdrożenia

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Cel:** w językach Waterloo można zapisywać pliki, pisać wielkie litery i symbole APL, debugger deasembluje 6809, a port RS-232 jest dostępny w UI i przez MCP.

**Architektura (RS-232):** wirtualny kabel `SerialLink` łączy istniejący punkt `rs232` maszyny z wymiennym urządzeniem z modułu.

**Architektura:** CBM DOS dostaje osobny stan dla każdego kanału, a zapis plików korzysta z istniejącego `D64Image.WriteFile`. Różnice klawiatury obsługuje `PetKeyboard` i sesja PET. Deasembler trafia do projektu procesora 6809. RS-232 dostaje nowy kontrakt, wystawiony tym samym wzorcem co pozostałe kontrakty emulatora.

**Technologie:** .NET 10, WPF, CommunityToolkit.Mvvm, xUnit, MCP aplikacji.

**Spec:** lista braków z zamknięcia T08, powtórzona w [README rdzenia PET](../../../src/Emulation/WpfApp4.Emu.Machines.Pet/README.md) (punkt „Ograniczenia”).

## Ustalenia z sond (2026-11-29, prawdziwe ROM-y)

- `save "x"` w microBASIC: zamknięcie kanału 0 (`$E0`), otwarcie `$F2` z nazwą `@0:x,SEQ,W`, `UNLISTEN`, potem od razu odczyt kanału 15 (`TALK 8`, `$6F`). Status musi być `00`, inaczej Waterloo zgłasza `Unable to open file`.
- Otwarcie do odczytu ma nazwę `0:hd.bas,SEQ,R`.
- `CbmDosEngine` ma jeden bufor i jedną pozycję odczytu dla wszystkich kanałów. `PetIeeeBus` woła `Close()` bez numeru kanału przy `UNLISTEN` (`$3F`), `UNTALK` (`$5F`) i `CLOSE` (`$Ex`).
- Tryb 6809, microBASIC: litera bez Shiftu daje małą, z Shiftem wielką.
- microAPL ma inny układ: `2` z Shiftem to `@`, klawisz `-` daje `=` (z Shiftem `+`), klawisz `:` daje `-` (z Shiftem `_`), `;` z Shiftem to `:`. Symbole APL są w zestawie `0xC00` generatora pod kodami klawiszy z Shiftem (`Shift+A` = ⍺).
- Pliki `*.moo.gz` mają w polu `BYTS` bajty każdej instrukcji, więc dają wzorzec jej długości. Nie mają mnemoników.
- W aplikacji nie ma kontraktu portu szeregowego. Jest `SerialHostEndpoint` (C64), którego SuperPET już używa pod nazwą urządzenia `rs232`.

## Zasady wspólne

- ROM-y i dyskietki Waterloo tylko lokalnie, nigdy w gicie. Testy na nich pomijają się, gdy plików brak (`SuperPetRomFact`).
- D80 i PRG pozostają tylko do odczytu. Zapis działa na D64 z włączonym `disk-write`. Pliki REL i komendy blokowe są poza zakresem.
- Zachowanie modeli PET w trybie 6502 się nie zmienia; ich testy i scenariusz MCP (43/43) muszą zostać zielone.
- 0 ostrzeżeń, napisy w `Strings.resx` i `Strings.pl.resx`, zero code-behind, aktualizacja checklisty i roadmapy.
- Gałąź `feature/superpet-gaps`; po zamknięciu fast-forward do `main`; bez push.

## Review Focus

1. Dwa pliki otwarte naraz (kompilator czyta źródło i pisze listing): każdy zachowuje swoją pozycję i treść (zadanie 1).
2. Reset, wyłączenie albo wysunięcie dyskietki przy otwartym pliku do zapisu: obraz zostaje bez niedokończonego pliku, a istniejący plik o tej nazwie nie znika (zadanie 2).
3. Brak miejsca w trakcie zapisu, także przy `@0:` (nadpisanie): status `72`, stary plik zostaje nietknięty (zadanie 2).
4. Wklejenie tekstu z wielkimi literami w BASIC-u PET (tryb 6502) działa jak dotąd, bez Shiftu (zadanie 3).
5. Dużo danych z RS-232 przy zamkniętym panelu, zmiana albo odłączenie urządzenia w trakcie transmisji, zerwane połączenie TCP: bufory mają limit, aplikacja się nie wiesza, a modem zgłasza `NO CARRIER` (zadanie 6).

## Kolejność

1 → 2 (zapis plików). Zadania 3 → 4 (klawiatura), 5 (deasembler) i 6 (RS-232) są od siebie niezależne. Zadanie 7 zamyka całość. Największy zysk dają zadania 1–3; po nich można przerwać i nadal mieć działającą całość.

---

### Zadanie 1: osobny stan kanałów w CBM DOS

**Pliki:** zmiana w `src/Emulation/WpfApp4.Emu.Machines.Pet/Ieee/` (`IIeeeDevice.cs`, `PetIeeeBus.cs`, `CbmDos/CbmDosEngine.cs`, `CbmDos/PetIeeeDiskDrive.cs`); testy `PetCbmDosTests.cs`, `PetIeeeBusTests.cs`.

**Interfejsy (produkuje):**
- `IIeeeDevice`: `void OpenName(byte channel)` (po `$Fx`), `void SelectChannel(byte channel)` (po `$6x`), `void EndTransfer()` (`UNLISTEN`/`UNTALK`: kończy fazę nazwy albo komendy, niczego nie zamyka), `void CloseFile(byte channel)` (po `$Ex`). Zastępują `OpenForRead`, `OpenForWrite` i `Close`.
- `CbmDosEngine` trzyma `ChannelState[16]`: tryb (`None`, `Read`, `Write`, `Append`), nazwę, typ, bufor i pozycję.

- [ ] Test `TwoOpenFiles_KeepTheirOwnPositions`: otwórz `A,SEQ,R` na kanale 2 i `B,SEQ,R` na kanale 3, czytaj na zmianę po jednym bajcie; oba strumienie wychodzą całe, a `Eoi` pojawia się przy ostatnim bajcie każdego.
- [ ] Test `Untalk_DoesNotRewindTheFile`: przeczytaj 3 bajty, `EndTransfer()`, `SelectChannel(2)`; następny bajt jest czwarty.
- [ ] Test magistrali: `$E2` trafia do `CloseFile(2)`, `$3F` i `$5F` do `EndTransfer()`.
- [ ] Uruchom testy: nowe padają.
- [ ] Przebuduj silnik i magistralę. `LOAD`/`SAVE` BASIC-a (kanały 0 i 1) zachowują dotychczasowe zachowanie.
- [ ] `dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pet.Tests`: wszystko zielone, w tym `Kernal_SavesTheExactProgram_AndSendsDosCommands`, `MicroPascal_RunsASequentialSourceFileFromDisk` i testy dysku z prawdziwym KERNAL-em.
- [ ] Commit: `refactor(emulation): keep CBM DOS state per channel`.

### Zadanie 2: zapis i dopisywanie plików sekwencyjnych

**Pliki:** `CbmDosEngine.cs`, `PetIeeeDiskDrive.cs`; testy `PetCbmDosTests.cs`, `SuperPetRealRomTests.cs`, `PetRealRomFidelityTests.cs`.

**Interfejsy:** nazwa `[@]d:nazwa[,SEQ|PRG|USR][,R|W|A]`; domyślnie `SEQ` i `R` dla kanałów 2–14. Status ustawia się już przy otwarciu: `00`, `26` (brak zapisu), `62`, `63` (plik istnieje bez `@`), `72` (pełna dyskietka). Plik trafia na obraz dopiero w `CloseFile` przez `D64Image.WriteFile(name, data, type, replace)`.

- [ ] Test `SequentialWrite_AppearsOnlyAfterClose`: otwórz `@0:x,SEQ,W` na kanale 2 → status `00`; wyślij `1,2,3`; katalog jest pusty; po `CloseFile(2)` jest jeden plik `x` typu SEQ o treści `1,2,3`.
- [ ] Test `Append_AddsToTheEnd`: plik `1,2`, otwarcie z `,A`, zapis `3`, zamknięcie → `1,2,3`.
- [ ] Test `OpenErrors_AreReportedAtOpen`: `26` na chronionym obrazie i D80, `62` dla braku pliku przy `R` i `A`, `63` przy `W` bez `@`.
- [ ] Testy z Review Focus: `Eject`/`Reset` z otwartym zapisem zostawia obraz bajt w bajt; przepełnienie przy `@0:` daje `72` i stary plik zostaje.
- [ ] Uruchom testy: padają. Zaimplementuj. Uruchom: przechodzą.
- [ ] Prawdziwe ROM-y: zastąp `SaveToDisk_IsRefused_AndLeavesTheImageUntouched` testem `MicroBasic_SavesAProgram_AndLoadsItBack`: `10 print 6*7`, `save "t"`, nowe uruchomienie maszyny, `load "t"`, `run` → ekran zawiera `42`. Dopisz test BASIC 4: `OPEN2,8,2,"X,S,W":PRINT#2,"ABC":CLOSE2`, potem odczyt przez `INPUT#` drukuje `ABC`.
- [ ] Jeśli Waterloo wyśle sekwencję, której DOS nie zna, zapisz ją ze śladu magistrali (`PetIeeeBus.GetTraceLog`) w teście, zanim ją obsłużysz.
- [ ] Commit: `feat(emulation): write sequential files on the PET drive`.

### Zadanie 3: wielkie litery w trybie 6809

**Pliki:** `PetKeyboard.cs`, `SuperPetBus.cs` lub `SuperPetMachine.cs` (przełączenie układu razem z procesorem); testy `SuperPetRealRomTests.cs`, `tests/Modules/WpfApp4.Modules.Pet.Tests`.

**Interfejsy:** `PetKeyboard.Layout { get; set; }` typu `enum PetKeyboardLayout { Commodore, Waterloo, WaterlooApl }`. Ustawia go płytka SuperPET: `Commodore` dla 6502, `Waterloo` dla 6809. W układzie `Waterloo` litery `A`–`Z` idą z Shiftem, a `a`–`z` bez.

- [ ] Test na ROM-ach: w microBASIC `print "Ab"` drukuje `Ab`; w profilu 6502 `PRINT "Ab"` daje to samo co dziś (kody ekranowe `1,2`).
- [ ] Pada → implementacja → przechodzi. Migawka przywraca układ razem z trybem procesora.
- [ ] Commit: `feat(emulation): type capital letters in Waterloo`.

### Zadanie 4: układ i symbole APL

**Pliki:** `PetKeyboard.cs` (tabela układu `WaterlooApl`), `PetEmulatorSession.cs` (zamiana znaku Unicode przed wpisaniem, `ScreenCharacter` dla APL), `CbmEmulatorSession.cs` (`protected virtual char Translate(char c)`, wołane w `TypeText` przed filtrem ASCII); testy jak wyżej.

**Interfejsy:** układ `WaterlooApl` obowiązuje, gdy działa 6809 i `Via.Ca2 == true`. Jedna tabela `symbol Unicode ↔ kod klawisza` służy w obie strony: do wpisywania i do `screenText`.

- [ ] Rozpoznanie (wynik trafia do README rdzenia): dla każdego klawisza, bez i z Shiftem, zapisz kod ekranowy w microAPL i obejrzyj jego glif z zestawu `0xC00`. Porównaj z układem z podręcznika Waterloo microAPL. Symbolu, którego glifu nie da się jednoznacznie rozpoznać, nie wpisuj do tabeli.
- [ ] Testy na ROM-ach (zachowanie, niezależne od tabeli): `2+3` → `5`; `2×3` → `6`; `⍳5` → `1 2 3 4 5`; `⍴1 2 3` → `3`; `X←7` i potem `X` → `7`; `screenText` pokazuje wpisane symbole jako Unicode.
- [ ] Pada → implementacja → przechodzi. Zrzut ekranu z symbolami obejrzany.
- [ ] Symbole składane z dwóch znaków (nadpisywanie przez Backspace) dodaj tylko, jeśli rozpoznanie pokaże, że ROM je składa; inaczej zapisz jako ograniczenie.
- [ ] Commit: `feat(emulation): type APL symbols in Waterloo microAPL`.

### Zadanie 5: deasembler MC6809

**Pliki:** nowy `src/Emulation/WpfApp4.Emu.Cpu.M6809/Disassembler6809.cs`; zmiana w `PetEmulatorSession.DisassembleAt`; testy `Disassembler6809Tests.cs`.

**Interfejsy:** jak w `Disassembler6502`: `static string Disassemble(ushort startPc, int instructionCount, Func<ushort, byte> readByte, ushort currentPc, IReadOnlySet<ushort>? breakpoints = null)`; wewnętrzne `static (string Text, int Length) Decode(ushort pc, Func<ushort, byte> readByte)`. Format linii jak w 6502: znacznik, `$ADRES`, bajty, mnemonik. Skoki względne pokazują adres docelowy. Tablica kodów według MC6809 Programming Manual, ze stronami `$10` i `$11` i wszystkimi trybami indeksowanymi. Nieznany kod to `???` o długości 1.

- [ ] Test `Length_MatchesEveryVector`: dla każdego wektora (te same pominięcia co w `M6809VectorTests`) `Decode(...).Length == Bytes.Length`. Jeśli `BYTS` zawiera też bajty spoza instrukcji, ustal to na pierwszym niepowodzeniu i zapisz w teście.
- [ ] Testy tekstu: `86 7F` → `LDA #$7F`; `10 8E 12 34` → `LDY #$1234`; `A6 84` → `LDA ,X`; `A6 98 05` → `LDA [$05,X]`; `AE C1` → `LDX ,U++`; `34 16` → `PSHS X,B,A`; `1F 89` → `TFR A,B`; `20 FE` pod `$1000` → `BRA $1000`; `8D 02` pod `$1000` → `BSR $1004`; `B7 EF F8` → `STA $EFF8`.
- [ ] Pada → implementacja → przechodzi.
- [ ] Podłącz w sesji PET. Zmień test modułu (zamiast listy bajtów oczekuj `$E000`) i napis `Pet_SuperPetNotes` w obu resx.
- [ ] Commit: `feat(emulation): disassemble MC6809 code`.

### Zadanie 6: wirtualne urządzenie RS-232 (rozszerzone na prośbę właściciela, 2026-11-29)

Jedno wirtualne urządzenie dla wszystkich emulatorów z portem: SuperPET, Plus/4, VIC-20, C64 i Kaypro. Po stronie
komputera to ich istniejący punkt `rs232` (zdarzenie bajtu wychodzącego i `TryEnqueueInput`); rdzeni nie zmieniamy.
Po drugiej stronie kabla są wymienne urządzenia z osobnego modułu.

**6a. Kabel i urządzenia.**
- `WpfApp4.Abstractions`: `ISerialPeripheral : IDisposable { void Receive(byte); bool TryRead(out byte); string Status; }`,
  `ISerialPeripheralFactory { string Id; string NameKey; ISerialPeripheral Create(); }`,
  `ISerialTextInput { bool Send(string) }` (urządzenie, w które można pisać), `SerialLink` (wybór urządzenia,
  przekazywanie bajtów, ostatnie 64 KB tego, co wysłał komputer; bezpieczny wątkowo).
- Nowy moduł `WpfApp4.Modules.SerialDevices` rejestruje fabryki w DI (bez pozycji w nawigacji): `terminal`
  (ręczne pisanie i podgląd), `loopback` (zwarte TXD-RXD), `modem` (podzbiór Hayes AT: `AT`, `ATZ`, `ATE0/1`, `ATI`,
  `ATD`/`ATDT`, `ATH`, `ATO`, `+++` z ciszą 1 s; numer `100` to wbudowana usługa echo) i `modem-tcp` (to samo,
  a `ATDT host:port` łączy się po TCP). Połączenia sieciowe są możliwe tylko po świadomym wyborze `modem-tcp`.
- Testy: loopback oddaje bajty w kolejności; modem odpowiada na komendy i błędy, dzwoni na `100`, `+++` z ciszą wraca
  do trybu komend (czas z `TimeProvider`); `modem` odmawia `host:port` (`NO CARRIER`), `modem-tcp` rozmawia
  z `TcpListener` na `127.0.0.1`; `SerialLink` nie gubi bajtów, gdy komputer chwilowo nie przyjmuje.

**6b. Podłączenie do emulatorów, UI i MCP.**
- Kontrakt `IEmulatorSerialController` (dostępność, lista urządzeń, podłączone, `Attach(id|null)`, status, `Send`,
  odczyt i czyszczenie wyjścia) i `IEmulatorSerialHost { IEmulatorSerialController? Serial }`; implementuje go wspólny
  `SerialPortViewModel`, a widok to wspólna kontrolka `SerialPortCard` w Abstractions (zero code-behind).
- Port tylko tam, gdzie miał go sprzęt: profile `superpet-*`, `plus4-*` (C16 i C116 nie mają ACIA), VIC-20, C64, Kaypro.
- MCP `emulator_control`: `serial_attach` (`peripheralId`, pusty odłącza), `serial_send` (`text`), `serial_read`,
  `serial_clear`; odpowiedź zawiera listę urządzeń, podłączone i status.
- Test na ROM-ach (`superpet-6502`, BASIC 4): z terminalem `POKE61427,30:POKE61426,11:POKE61424,65` daje `A`
  w wyjściu, a po `Send("Z")` `PRINT PEEK(61424)` drukuje `90`; z loopbackiem wysłane `65` wraca w rejestrze.
  Dla pozostałych maszyn test, że bajt przechodzi w obie strony przez ich własny port.
- Rozpoznanie w Waterloo (nie blokuje): czy microBASIC albo microEditor używają portu; wynik do README.

### Zadanie 7: zamknięcie

- [ ] README rdzenia PET (punkt „Ograniczenia”), `machine-capabilities-checklist.json` (`platformSpecificTodo`), `machines-roadmap.md`, napis `Pet_SuperPetNotes` i `Pet_DiskHint`.
- [ ] `import_verify` (build z 0 ostrzeżeń, testy, checklista, brak ROM-ów w gicie).
- [ ] W działającej aplikacji przez MCP: scenariusze PET i SuperPET rozszerzone o zapis i odczyt pliku w Waterloo, wielkie litery, przykład APL, widok debuggera 6809 i `serial_send`/`serial_read`; `smoke.py` dla wszystkich maszyn; zrzut panelu obejrzany.
- [ ] Fast-forward do `main`, bez push.

## Poza planem

- Dźwięk SuperPET, odsłuch uchem i test na fizycznej klawiaturze wymagają człowieka.
- Wektory 6809 dla pozostałych kodów operacji: warto dodać, jeśli zadanie 5 albo Waterloo ujawni błąd procesora.
