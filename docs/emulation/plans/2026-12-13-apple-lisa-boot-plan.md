# Apple Lisa — plan uruchomienia systemu operacyjnego

## Cel i zakres

Szczegółowa lista zadań potrzebnych do przejścia od obecnego stanu emulatora Apple Lisa (ekran startowy boot ROM-u) do pełnego uruchomienia systemu operacyjnego: najpierw z dyskietki 400K (*LisaTest*, *BLU*, *MacWorks XL*), a docelowo **Lisa Office System (7/7)** z dysku twardego ProFile.

Dokument obejmuje wymagania sprzętowe, programowe (UI/MCP/testy/wydajność/snapshoty), politykę nośników oraz kryteria odbioru kolejnych kamieni milowych. Opis obecnie działającej funkcjonalności utrzymuje nadrzędny dokument [apple-lisa.md](../apple-lisa.md).

## Stan

- **Status:** `plan`
- **Aktualizacja:** `2026-12-13`
- **Punkt wyjścia:** lokalny boot ROM `roms/applelisa/boot_h.rom` (16 KiB, przeplatane `341-0175-H` / `341-0176-H`) przechodzi testy startowe, rysuje panel „RESTART / STARTUP FROM …”, przesuwa kursor myszy i podświetla obszary panelu, ale nie uruchamia jeszcze żadnego nośnika.
- **Docelowa kolejność kamieni milowych:** `M1a` (kliknięcia przez `$FF`+id) → `M1b` (ramkowanie klawiatury `$80`+kod i `$01B2`) → `M1c` (RTC / identyfikacja COPS) → `M3` (konteksty MMU i BusError) → `M2` (stacja dyskietek 400K) → `M4` (dysk ProFile) → `M5` (audio / Widget / SCC B).

---

## Etap 0 — Stan bazowy (już zaimplementowane)

- [x] Rdzeń Motorola 68000 (5.09376 MHz) i segmentowe MMU (tryb `SETUP`, deskryptory SOR/SLR dla kontekstu 0).
- [x] Framebuffer 720×364 mono 1-bit z wyborem strony wideo (`$E800`) i zegarem ramki 60 Hz + impuls VBL (`$F800` bit 2).
- [x] Dwa układy VIA 6522 (`CopsVia` pod `$00DD81`, `ParallelVia` pod `$00D901`) oraz SCC 8530 (`$00D241`, kanał A na wspólnym panelu szeregowym).
- [x] Podstawowy model COPS HLE (`LisaCops`): handshake komend na PB6 (`CRDY`), kolejka bajtów na Porcie A + impuls CA1, pakiety myszy `[$00, dx, dy]` ze znacznikiem obecności `$86`, przycisk `$87`/`$07`, skalowanie `LisaMouse` oraz `LisaKeyboard.KeyDown = 0x80` / `Release()`.
- [x] Integracja WPF i MCP: `AppleLisaModule`, `AppleLisaViewModel`, `AppleLisaEmulatorSession` (`IRasterMachineSession, IDisposable` — jeszcze bez `IMediaHolder`/`IEmulatorDiskDrives`), `send_text`, `set_mouse`, `get_pointer`, `move_pointer`, mysz hosta nad ekranem, debugger 24-bitowy.
- [x] Lokalny boot ROM obecny w `roms/applelisa/boot_h.rom` (`16384` B) i moduł `applelisa` włączony w `src/WpfApp4/appsettings.json`.

---

## M1 — Pełny COPS: kliknięcia, klawiatura i zegar (`M1a` → `M1b` → `M1c`)

### M1a — Kliknięcia na panelu startowym przez ścieżkę `$FF`+id

**Stan zmierzony:** bit 5 w `$02A2` jest ustawiany w `$FE1A18` i `$FE2624` i **nigdzie w obrazie boot ROM-u nie jest zerowany**. Zwykłe bajty przycisku `$87`/`$07` są już wysyłane przez model i ignorowane przez ROM (78 072 → 78 072 ciemnych pikseli). Panel startowy obsługuje zdarzenia ścieżką **`$FF`+id**, która omija bramkę `$02A2` bit 5 (zmierzone: `$FF,$F1` zmienia obraz z 78 101 na 103 205 ciemnych pikseli).

- [x] **Wykorzystać ścieżkę `$FF`+id** dla reakcji panelu startowego zamiast ścieżki `$87`/`$07` w `LisaCops` / sesji Lisy (w tym obsłużyć wywołanie przy zerowej delcie ruchu kursora, gdy użytkownik klika w miejscu).
- [x] **Rozwiązać bloker pętli `$FE2D0C`:** gdy kursor stoi nad obszarem panelu, ROM kręci się w `$FE2D0C` i przyjmuje wyłącznie `$00` (kolejny pakiet ruchu) oraz `$06` (odłączenie myszy). Ustalić i zaimplementować dokładną sekwencję wyjścia z `$FE2D0C` do obsługi wyboru ikony/przycisku.
- [x] **[Hipoteza do weryfikacji] Znak NMI i komendy `$00` / `$50` / `$60` COPS:** sprawdzić na disassemblu ROM-u i źródłach sprzętowych, czy komendy `$00`/`$50`/`$60` konfigurują znak NMI / tryb klawiatury COPS i czy mają wpływ na dalszą ścieżkę po panelu startowym.
- [ ] **Weryfikacja M1a:**
  - [ ] Test z lokalnym ROM-em potwierdzający reakcję panelu na kliknięcie i zmianę stanu/ekranu.
  - [x] Weryfikacja w uruchomionej aplikacji przez MCP (`move_pointer` + kliknięcie + `window_control` `screenshot`).

### M1b — Ramkowanie klawiatury `$80`+kod i odczyt `$01B2`

**Stan zmierzony:** `LisaKeyboard` ma już `KeyDown = 0x80` i `Release()`. Nierozstrzygnięty pozostaje protokół po stronie ROM-u: reader ROM-u oczekuje ramkowania `$80`+kod i zapisuje wynik do `$01B2`, którego w obecnym stanie panelu nikt nie czyta.

- [x] **Ramkowanie `$80`+kod i śledzenie `$01B2`:** ustalić w ROM-ie i sterowniku, w jakiej fazie `$01B2` jest odczytywane oraz dostosować kolejkowanie zdarzeń klawiatury w `LisaCops` / `LisaKeyboard` do wymaganego ramkowania.
- [ ] **Zweryfikowana matryca klawiatury:** zastąpić tymczasową tabelę w `LisaKeyboard.cs` zweryfikowaną matrycą Apple Lisa (wg *Lisa Hardware Manual Sep 1982* / MAME), łącznie z modyfikatorami (Shift, Option, Apple/Command, Caps Lock).
- [ ] **Weryfikacja M1b:**
  - [x] Test jednostkowy ramkowania `$80`+kod i mapowania matrycy (bez ROM-u).
  - [x] Test z lokalnym ROM-em z weryfikacją zapisu pod `$01B2` i reakcji odbiorcy (jasne kryterium, kiedy klawiatura jest uznana za działającą).

### M1c — RTC i identyfikacja COPS

- [x] **Identyfikacja klawiatury i reset COPS:** sekwencja `$87`, `$07`, `$80` + ID (`$2F`) po zwolnieniu resetu przez ORB0/DDRB0 (`$FE0AAA-$FE0AC4`); ROM zapisuje ID do `$01B2` i ustawia `$0180=$01000004`. Asercja resetu jest niewidoczna na porcie (bajt wyjściowy już był zerowy), więc model reaguje na zwolnienie. `$FB` dochodzi do `$FE2DD8`, ale rejestry `$FCC001`/`$FCC005` nie są zdekodowane — efektu wyłączenia nie ma i nie ma czego pokazać w MCP.
- [x] **Zegar czasu rzeczywistego (RTC):** komenda `$02` (wołana z `$FE24D4` do `$FE12A0`), odpowiedź `$80`, znacznik `$E0-$EF`, pięć bajtów BCD z zegara hosta do `$1B9-$1BF`.
- [x] **Wersjonowanie snapshotu:** `SaveStateVersion` = 2 (najstarsza wspierana 1), `Migrate` maskuje zatrzaski `SEG1`/`SEG2` starego pliku do jednego bitu, test odtworzenia wersji 1 przechodzi.
- [x] **Weryfikacja M1c:** testy jednostkowe RTC, identyfikacji i odtwarzania starego/nowego snapshotu (`LisaCopsTests`, `LisaBootRomTests`, `AppleLisaModuleTests`).

---

## M3 — Konteksty MMU, `BusError` i czysta szyna (przed dyskietką)

**Dlaczego przed M2:** boot ROM działa wyłącznie w kontekście 0 (Supervisor). Jeśli konteksty User (`SEG1`/`SEG2`) i wzrost stosu przez `BusError` zostaną na później, pierwszy boot z dyskietki będzie się wywracał po przejściu jądra w tryb User, a objawy będą wyglądały na błąd loadera dyskietek.

- [ ] **Poprawne 2-bitowe konteksty MMU (`src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaMmu.cs`, `AppleLisaBus.cs`):**
  - [x] Połączyć przerzutniki `$E008/$E00A` (`SEG1`, bit 0) i `$E00C/$E00E` (`SEG2`, bit 1) w jeden **2-bitowy numer kontekstu (0..3)** dla wszystkich dostępów User (`UserProgram` i `UserData` używają `(SEG2 << 1) | SEG1`).
  - [x] Użyć aktywnego kontekstu z zatrzasku `SEG1`/`SEG2` w `TryReadMmuRegister` / `WriteMmuRegister` przy odczycie i zapisie deskryptorów SOR/SLR.
- [ ] **Obsługa wyjątków `BusError` i segmentów stosu:**
  - [x] Zweryfikować generowanie i ramkę `BusError` w `Cpu68000` dla segmentów stosu rosnących w dół (SLR typ 4 i 6) oraz naruszeń praw zapisu (SLR typ 4 i 5) — Lisa OS polega na `BusError` do rozszerzania stosu.
  - [x] Zweryfikować translację `LisaSpace.Special` dla niezerowego `SOR`.
- [ ] **Usunąć konkretny fallback RAM w przestrzeni I/O (`AppleLisaBus.cs`):**
  - [x] W `ReadPhysical` (`AppleLisaBus.cs`, linia 217: `if (address < _ram.Length) return _ram[address];`) oraz `WritePhysical` (`AppleLisaBus.cs`, linia 244: `if (address < _ram.Length) _ram[address] = value;`) usunąć fallback do `_ram`, który powoduje, że niezdekodowane dostępy `LisaSpace.Io` (adresy poniżej `_ram.Length` nietrafiające w rejestr urządzenia) cicho czytają lub nadpisują fizyczny RAM.
  - [x] Pokryć testem jednostkowym: odczyt/zapis w segmencie `LisaSpace.Io` pod niezdekodowanym adresem nie czyta i nie modyfikuje `_ram`.
- [ ] **Rejestry statusu `$F800` i kontroli `$E000-$E01E`:**
  - [x] Uzupełnić bity statusu `$F800` (FDIR, parity/hard-error, soft-error, vertical retrace) i zweryfikować polaryzację `$E018`/`$E01A` oraz zachowanie `$E014`/`$E016` i `$F000`.
- [ ] **Weryfikacja M3:**
  - [x] Testy jednostkowe wszystkich 4 kontekstów MMU, dostępu SOR/SLR w kontekstach 1–3, wzrostu stosu, `BusError` oraz izolacji `LisaSpace.Io` od `_ram`.

---

## M2 — Stacja dyskietek Sony 400K

**Cel:** pierwszy boot z obrazu dyskietki 400K dostarczonego przez użytkownika (*LisaTest*, *BLU*, *MacWorks XL* lub dyskietka instalacyjna *Lisa OS*).

- [ ] **Decyzja architektoniczna (wybrać przed implementacją):**
  - [ ] **Wariant A (zalecany na start — HLE shared-RAM):** emulacja w C# komend kontrolera 6504 zapisywanych przez 68000 w `_floppyRam` (`$00C000-$00C7FF`, nieparzyste bajty). Nie wymaga osobnego 4 KiB ROM-u I/O (`341-0290-B`).
  - [ ] **Wariant B (LLE):** pełna emulacja procesora 6504 + IWM + GCR + 4 KiB ROM I/O.
- [ ] **Kontroler `LisaFloppyController` (dla Wariantu A):**
  - [ ] Obsługa bloku komend/statusu w `_floppyRam` (`gobyte`, funkcja, napęd, strona, sektor, ścieżka, prędkość, format, kod błędu, status przerwania).
  - [ ] Odczyt i zapis sektorów 512 B wraz z **12-bajtowym buforem tagów** (wymagane przez boot ROM i Lisa OS).
  - [ ] Komendy napędu: `clamp` / `unclamp`, `eject`, `format`, status dysku (obecność nośnika, ochrona zapisu).
  - [ ] Przerwanie **FDIR** (Floppy Disk Interrupt Request): linia IRQ poziomu 1 oraz bit **PB4 VIA klawiatury** (`$00DD81`), nie bit `$F800` — tak podaje 1981 Reference Manual s. 42 i 1982 §6.
- [ ] **Formaty obrazów dyskietek:**
  - [ ] **`.dc42` (DiskCopy 4.2)** — pełny odczyt i zapis danych + 12-bajtowych tagów sektorów oraz sum kontrolnych nagłówka.
  - [ ] Opcjonalnie surowe `.img` / `.dsk` (400 KiB) z pustymi/domyślnymi tagami.
- [ ] **Integracja z UI, MCP, blokadami nośników i snapshotami:**
  - [ ] Implementacja `IMediaHolder` i `IEmulatorDiskDrives` w `AppleLisaEmulatorSession` / `AppleLisaViewModel` (`disk_insert`, `disk_eject`, `disk_save`) z `MediaLocks.Sync` / `MediaLocks.Claim` oraz `MediaFileVersion` (wzorem modułów Macintosh/Amiga, zgodnie z `src/Emulation/AGENTS.md`).
  - [ ] Podbicie `SaveStateVersion` (w `AppleLisaEmulatorSession`) + zapis stanu FDC w `AppleLisaMachineSnapshot` + **test odtworzenia starego snapshotu** (migracja lub kontrolowana odmowa).
  - [ ] Dodać wpisy gotowości opcjonalnych lokalnych obrazów `.dc42` do `scripts/rom-readiness.py`.
- [ ] **Kryterium wydajności (`emulation-performance`):**
  - [ ] Zero alokacji per cykl w `AppleLisaBus` i `LisaMachineClock`; pusty/nieaktywny napęd nie dodaje mierzalnego narzutu.
  - [ ] Pomiar przed/po w Release (best-of-N) udokumentowany w commicie i znacznikiem `// perf-reviewed YYYY-MM-DD: ...`.
- [ ] **Weryfikacja M2:**
  - [ ] Testy jednostkowe protokołu shared-RAM, parsera `.dc42` (dane + tagi), FDIR i wersji snapshotów (bez ROM-u).
  - [ ] Test integracyjny i weryfikacja w uruchomionej aplikacji przez MCP (`emulator_media` + `emulator_control` + **`window_control` `screenshot`**): boot ROM ładuje sektor rozruchowy i uruchamia obraz dyskietki użytkownika.

---

## M4 — Dysk twardy ProFile 5 MB / 10 MB na porcie równoległym

**Cel:** pełne uruchomienie **Lisa Office System (7/7)** z dysku twardego ProFile (profil `lisa2-5`).

- [ ] **Urządzenie `LisaProFileDrive` podpięte do `ParallelVia` (`$00D901`):**
  - [ ] Linia **OCD** (Open Cable Detect) na VIA2, aby boot ROM wykrywał obecność dysku ProFile.
  - [ ] Handshake linii sterujących na Porcie B VIA2 (`BSY`, `CMD`, `R/W`, `STRB`, `PARITY`, `RESET`) oraz transfer bajtów przez Port A + CA1/CA2.
  - [ ] Maszyna stanów protokołu ProFile: sekwencja gotowości (`$01` / `$55`), 6-bajtowa komenda (`$00` Read, `$01` Write, `$02` Write+Verify, `$03` Write Spare Table), transfer **532-bajtowych bloków** (20 B tagów + 512 B danych) i 4-bajtowego statusu.
- [ ] **Obrazy dysków ProFile:**
  - [ ] Obsługa obrazów 5 MB (9728 bloków × 532 B) i 10 MB (19456 bloków × 532 B) dostarczonych przez użytkownika + możliwość utworzenia pustego obrazu do instalacji z `.dc42`.
  - [ ] Dodać wpisy gotowości lokalnych obrazów ProFile do `scripts/rom-readiness.py`.
- [ ] **Integracja z UI, MCP, blokadami nośników, snapshotami i wydajnością:**
  - [ ] Podpięcie ProFile pod `IMediaHolder` / `IEmulatorDiskDrives` (`MediaLocks`, `MediaFileVersion`, `emulator_media`, `emulator_control`).
  - [ ] Podbicie wersji snapshotu + zapis stanu ProFile w `AppleLisaMachineSnapshot` + **test odtworzenia starego snapshotu**.
  - [ ] Pomiar wydajności w gorącej ścieżce (`emulation-performance`, brak alokacji per cykl, brak kosztu przy odłączonym ProFile, znacznik `// perf-reviewed YYYY-MM-DD: ...`).
- [ ] **Weryfikacja M4:**
  - [ ] Testy jednostkowe handshake'u VIA2, komend Read/Write 532 B i wersji snapshotów (bez ROM-u).
  - [ ] Weryfikacja w uruchomionej aplikacji przez MCP (**w tym `window_control` `screenshot`**): boot ROM wykrywa ProFile, uruchamia Lisa Office System do pulpitu, działają mysz, kliknięcia, klawiatura i zapis na dysk.

---

## M5 — Dopełnienie pełnego systemu

- [ ] **Audio (głośnik):** generowanie PCM z shift registera `CopsVia` (VIA1) + 3-bitowa regulacja głośności (Port B), wyjście WinMM i nagrywanie WAV w sesji oraz MCP.
- [ ] **Dysk wewnętrzny Widget (`lisa2-10`):** rozszerzony protokół równoległy dysku 10 MB Widget dla profilu `lisa2-10` (`HasWidget = true`).
- [ ] **Port szeregowy SCC 8530:** podpięcie kanału B i opcjonalne taktowanie nadawania.
- [ ] **Save States:** pełne testy regresyjne zapisu/odtworzenia obejmujące COPS + RTC + MMU + FDC + ProFile + Audio.

---

## Ślad realizacji 2026-12-13

Zmierzone harnessem poza repo i potwierdzone w działającej aplikacji (zrzuty w `%TEMP%\wpfapp4-verify\`):

| Etap | Wynik |
| :--- | :--- |
| M1a | kliknięcie w „STARTUP FROM …" to bajt **`$06`** (press) i `$86` (release): ROM sam robi hit-test, `$06` opuszcza pętlę `$FE2D0C`, zwraca id obszaru (`$FE1AAA` buduje wpisy `[id,x0,y0,x1,y1]`, panel porównuje zwrócony bajt z `$F1`/`$F2`/`$F4`). PC `$FE2DC6` → `$FE213E`, ciemne piksele 80 013 → 76 798, panel znika, ROM czeka na kontroler dysku. Ścieżka `$FF`+id istnieje, ale dla myszy nie jest potrzebna; hipoteza NMI okazała się zbędna do kliknięcia |
| M1b | ramkowanie potwierdzone: `$80`+kod zapisuje `$01B2` (`$FE2D7C`), goły kod jest odrzucany. Odczyt `$01B2` tylko w `$FE3642`, maskuje `$3F`, więc bit key-down nigdy do niego nie dociera — key-up nie ma obserwatora i nie jest wysyłany. Macierz klawiszy nadal niepotwierdzona |
| M3 | kontekst User = `(SEG2<<1)|SEG1` potwierdzony instrukcją (Sep 1982 §2.3.4, §4.4.2), MAME i samym ROM-em (`$FE0352` liczy `0→1→3→2→0`). Po naprawie ROM przechodzi własny test kontekstów (`$01B0`: `$1000` → `$0000`), dochodzi do testu video, a ramka BusError zachowuje SSP (`A7=SSP=$00FFF2`, `USP=$021DFE`). Fallback `_ram` w przestrzeni I/O usunięty; `$F801` czyta `$0F` bezczynnie i `$0B` w oknie retrace |
| M1c | zegar i identyfikacja: po 3 M instrukcji CPU stoi w pętli CA1 `$FE2DBE` z `$01B2=$2F` i `$0180=$01000004`; gdy ogłoszenie klawiatury jest odrzucone, `$01B2=$00` i `$0180=$00800004`, czyli reagują flagi ROM-u, nie sam bajt. Wejście w czytnik zegara (`PC=$FE12A0`) daje `ClockRequests=1` i blok `$1B9-$1BF = $80 $E0 $13 $14 $52 $44 $02` z `SR=$2704` (carry clear). `$80`+`$FB` przenosi CPU do `$FE1E28` bez zmiany ramki (78 100 pikseli) i bez `halted`/`shutdown`. Snapshot podbity do wersji 2 z migracją zatrzasków |

Nierozstrzygnięte: **FDIR nie jest bitem `$F800`** — to PB4 VIA klawiatury (1981 Reference Manual s. 42, 1982 §6), więc pozycję M2 trzeba czytać inaczej; bit 3 `$F801` (bus timeout) nie jest modelowany, co ma znaczenie dla współdzielonej pamięci FDC; macierz klawiszy zostaje niepotwierdzona.

## Polityka nośników i zestawienie plików lokalnych

Zgodnie z `src/Emulation/AGENTS.md` (sekcja *Local firmware and ROMs*): **boot ROM Lisy oraz obrazy systemów Apple (*LisaTest*, *MacWorks XL*, *Lisa OS 7/7*) są oprogramowaniem chronionym prawem autorskim.** Repo ich nie pobiera ani nie dystrybuuje — dostarcza je użytkownik w ignorowanym katalogu `roms/applelisa/`. Wyjątkiem jest **BLU** (*A Basic Lisa Utility*, James MacPhail / Sigma Seven Systems): autor udostępnia je bezpłatnie na swojej stronie, więc obraz 400K `BLU090_400k.dc42.zip` został wzięty bezpośrednio od niego i leży rozpakowany w `roms/applelisa/blu400/` (nie jest commitowany — `roms/` jest ignorowane, w repo zostaje tylko suma kontrolna w `roms/manifest.json`). Gotowość plików lokalnych sprawdza się jednym poleceniem: `python scripts/rom-readiness.py` — brak firmware'u wolnego lub złego rozmiaru to blokada, a brak opcjonalnego nośnika tylko raport.

| Kamień milowy | Wymagane pliki lokalne |
| :--- | :--- |
| **M1a–M1c, M3** (panel, COPS, MMU) | `roms/applelisa/boot_h.rom` (16 KiB, przeplatane `341-0175-H` / `341-0176-H`) — już obecny lokalnie |
| **M2** (pierwszy boot z dyskietki) | `boot_h.rom` + obraz dyskietki 400K `.dc42`: **BLU jest już lokalnie** (`roms/applelisa/blu400/BLU090_400k.dc42`, wolny od autora), *LisaTest* i *MacWorks XL* tylko z własnych nośników użytkownika |
| **M4** (pełny Lisa Office System 7/7) | `boot_h.rom` + własny obraz dysku ProFile 5 MB/10 MB (lub zestaw własnych dyskietek instalacyjnych `.dc42`) |

---

## MCP

Nowe funkcje w kolejnych etapach muszą pozostać sterowalne i obserwowalne przez `wpfapp4-runtime`:

- **M1a–M1c:** `emulator_control` (`send_text`, `set_mouse`, `get_pointer`, `move_pointer`) + odbiór wizualny przez `window_control` `screenshot`.
- **M2 i M4:** `emulator_media` i `emulator_control` (`disk_insert`, `disk_eject`, `disk_save`, pole `disks` przez `IEmulatorDiskDrives`) dla stacji dyskietek Sony 400K oraz dysku ProFile/Widget + `window_control` `screenshot`.
- **M5:** przechwytywanie audio WAV przez istniejący kontrakt audio runtime.

Po wdrożeniu każdego etapu zaktualizować [apple-lisa.md](../apple-lisa.md), [machines-roadmap.md](../machines-roadmap.md), [machine-capabilities-checklist.json](../machine-capabilities-checklist.json) (przez `scripts/emulation-checklist.ps1`) oraz [mcp-coverage.md](../../mcp-coverage.md).

## Powiązane materiały

- [Dokumentacja Apple Lisa](../apple-lisa.md)
- [Roadmapa maszyn](../machines-roadmap.md)
- [Dokończenie maszyn oznaczonych jako częściowe](2026-12-13-finish-partial-machines.md)
- [Macierz pokrycia MCP](../../mcp-coverage.md)
