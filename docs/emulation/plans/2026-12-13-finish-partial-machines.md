# Dokończenie maszyn oznaczonych jako częściowe

## Cel i zakres

Domknąć dziesięć maszyn, które [roadmapa](../machines-roadmap.md) opisuje jako częściowe, do
[Definition of Done](../machines-roadmap.md#5-checklista-akceptacyjna-każdej-maszyny-definition-of-done): boot w działającej
aplikacji, weryfikacja przez runtime MCP, brakujących funkcji sprzętowych dopisane do kodu albo świadomie odrzucone.

Poza zakresem: nowe maszyny z fazy 4 roadmapy, tryb CGB w Game Boyu, zestaw ECS w Amidze, PCI i Mega-CD/32X.

## Stan

plan. Aktualizacja: 2026-12-13. Właściciel tematu: [roadmapa maszyn](../machines-roadmap.md) (stan funkcji) i
[checklista możliwości](../machine-capabilities-checklist.json) (status per kontrakt). Ten plan nie powtarza ich tabel;
podaje kolejność prac, kryteria ukończenia i przypisanie modeli.

## Zasoby ROM

Sprawdzenie lokalnego, nieśledzonego katalogu `roms/`: `python scripts/rom-readiness.py` (kod 1 = blokada). Wynik
2026-12-13 — każdy obraz firmware ma oczekiwany rozmiar:

| Maszyna | Plik lokalny | Pochodzenie |
| :--- | :--- | :--- |
| Amiga 500 | `amiga/kick13.rom`, `amiga/kick204.rom` | zrzut użytkownika; dodatkowo EmuTOS 1.4 (GPL-2.0) |
| Atari ST | `atarist/etos192k.img` | EmuTOS (GPL-2.0) |
| Apple Lisa | `applelisa/boot_h.rom` | zrzut użytkownika z `A2_ROMsCollection.zip`: 341-0175-H (bajt wysoki) i 341-0176-H (bajt niski) przeplatane w słowa 68000; suma `4EB245A5…` |
| Macintosh | `macintosh/mac-512k.rom`, `mac-plus.rom` | zrzut użytkownika |
| Sinclair QL | `sinclairql/ql_js.rom`, `ql_mg.rom` | Minerva 1.98 (dozwolona do emulacji) — patrz ryzyka |
| IBM PC | `ibm-pc-5150/*` (GLaBIOS), `ibm-pc-at-5170/*` (zrzut), `ibm-pc-386/BIOS-bochs-legacy.bin`, `ibm-vga/vgabios-lgpl-8086.bin` | GLaBIOS i Bochs są otwarte, BIOS AT pochodzi od użytkownika |
| X68000 | `x68000/iplrom.dat` (128 KiB), `x68000/cgrom.dat` (768 KiB) | kopia z lokalnego pakietu `x68000/archive-v39/keropi` |
| Sega Mega Drive | `megadrive/ayther-homebrew-v0.1.0.bin` | AYTHER Homebrew 0.1.0, kod MIT i zasoby CC0-1.0; suma zgodna z `SHA256SUMS` wydania |
| NES, Game Boy | obrazy testowe `.nes`/`.gb` w `roms/nes`, `roms/gameboy` | projekty testowe z własnymi licencjami |

Blokad nie ma: `roms/applelisa/boot_h.rom` powstał ze zrzutów użytkownika, a obraz kartridża Mega Drive jest wolny.
Plan nie pobiera firmware bez licencji na redystrybucję, tak jak `roms/68000-test-firmware/README.md`; pobierany jest
tylko obraz wolny lub z licencją, zrzut firmware wyłącznie od użytkownika.

## Ślad weryfikacji 2026-12-13

Cztery maszyny partii ROM-ready uruchomione w aplikacji i sprawdzone zrzutem ramki (`emulator_control` `screenshot`;
dla maszyn bitmapowych `status.screenText` jest pusty, więc rozstrzyga obraz):

| Maszyna | Profil i ROM | Wynik |
| :--- | :--- | :--- |
| Amiga 500 | `a500-pal-512k`, `roms/amiga/kick13.rom` | ekran „insert disk" Kickstara 1.3, poprawny |
| Macintosh Plus | `mac-plus`, `roms/macintosh/mac-plus.rom` | ROM wykonuje kod i rysuje migający znak zapytania (brak dysku startowego), poprawny |
| Atari ST 520 | `st-520-pal`, `roms/atarist/etos192k.img` | pulpit GEM z menu, ikonami DISK A, DISK B i koszem, poprawny |
| Apple Lisa | `lisa2-5`, `roms/applelisa/boot_h.rom` | po naprawie T11: ROM przechodzi próbniki sprzętowe, CPU nie gaśnie, ramka pokazuje panel startowy ROM-u (RESTART / STARTUP FROM …, ikona PROFILE 4.0, wskaźnik) — `PC` stabilny w `$FE2DC6`, pętla oczekiwania na CA1 klawiatury; zrzut w aplikacji potwierdzony |
| Sinclair QL | `ql-js`, `roms/sinclairql/ql_js.rom` (Minerva 1.98) | **nie defekt:** niebieskie pole z prostokątem magenta to poprawny ekran Minervy po starcie (papier okien `#1`/`#2` z tabeli `tv_def`, kursor SuperBASIC w pasku komend `#0`), potwierdzone odtworzeniem klatki co do piksela; `PRINT 2+2` wypisuje `4`, F1 wybiera monitor bez fallbacku do TV. Czerwony test ROM-u wzywał adresy wewnętrzne ROM-u JS, których w Minerwie nie ma — poprawiony |

Zrzuty zostały w katalogu tymczasowym `%TEMP%\wpfapp4-verify\`; instancje maszyn usunięte ze strony startowej po
weryfikacji, żeby nie zmieniać stanu aplikacji użytkownika.

## Etapy

### T01. Gotowość ROM i bramka startowa

- [x] `scripts/rom-readiness.py` raportuje nazwy, rozmiary i dostawcę każdego obrazu; kody wyjścia rozróżniają brak obrazu wolnego od brakującego zrzutu użytkownika.
- [x] X68000: `iplrom.dat` i `cgrom.dat` w katalogu oczekiwanym przez `X68000EmulatorSession`, QL: `ql_js.rom` w `roms/sinclairql`.
- [x] Obraz kartridża Mega Drive w `roms/megadrive/` (T10).
- [x] `roms/applelisa/boot_h.rom` (T11) — 16 KiB ze zrzutów użytkownika, wektor resetu `SSP=$00000480`, `PC=$00FE00F6`.

### T02. Sinclair QL — `sinclairql`

Opis: [sinclair-ql.md](../sinclair-ql.md). Pliki: `QlIpcHle.cs`, `Zx8302Peripheral.cs`, `SinclairQlBus.cs`.

- [x] Start do promptu SuperBASIC na lokalnym ROM-ie (Minerva 1.98): baner z „F1/F2 sets monitor/TV" (ok. 2 s), po F1 układ `mon_def`, bez klawisza po 12,24 s `tv_def`; `PRINT 2+2` wypisuje `4`. Sprawdzone harnessem i ścieżką sesji modułu, dwa nowe testy regresyjne.
- [ ] Odtworzenie fizycznego 8049 (sweep, modulacja pitch, dokładna fala) zamiast HLE IPC, z testem porównującym kolejność rekordów.
- [ ] Dekodowanie rekordów, preambuły i sum QLAY przy odczycie `.mdv` oraz model błędów sygnału.
- [ ] `Cpu68000` na 8-bitowej szynie 68008 z contention ZX8301 albo jawne udokumentowanie, że różnica nie wpływa na QDOS.
- [ ] Paleta trybu 4-kolorowego, kolor kursora i bity `$18020`/`$18063` do potwierdzenia na sprzęcie (dziś bez dowodu, celowo nietknięte).
- [ ] Zrzut ekranu startu QL z aplikacji przy prędkości `realtime` (przy `unlimited` baner F1/F2 jest nieuchwytny).

### T03. Atari ST — `atarist`

Opis: [atari-st.md](../atari-st.md). Pliki: `AtariStEmulatorSession.cs`, `AcsiController`, `Ikbd`.

- [x] Odbiór bootowania EmuTOS z `etos192k.img` w aplikacji: pulpit GEM z menu, ikonami DISK A, DISK B i koszem; zrzut ekranu potwierdzony 2026-12-13. Odbiór ACSI pozostaje otwarty.
- [ ] ACSI ponad poziom komend: sektor po sektorze z harmonogramem DMA i testem na lokalnym obrazie `.hd`.
- [ ] Pełna mapa klawiatury IKBD i host MIDI albo odrzucenie z wpisem w roadmapie.
- [ ] `zeroWarningsAndUnitTests` z `partial` na `implemented`.

### T04. Macintosh Classic — `macintosh`

Opis: [macintosh-classic.md](../macintosh-classic.md). Pliki: `Via6522` (Macintosh), `IwmController`, `Scc8530`.

- [ ] VIA: polaryzacja i kształt 1SEC oraz rejestr testowy zamiast no-op, z testem czasu przerwania.
- [ ] SCSI: kontroler i boot z dysku twardego albo decyzja o braku z wpisem w opisie.
- [ ] Próba startu System 6 lub 7 z lokalnego dysku na profilu `mac-plus`; wynik i ograniczenia w opisie maszyny.

### T05. Amiga 500 — `amiga`

Opis: [amiga.md](../amiga.md). Pliki: `AmigaAgnus`, `AmigaDenise.Sprites.cs`, `Paula`.

- [ ] Arbitraż slotów DMA dla Blittera i sprite'ów: zajęte sloty odejmują czas CPU i Coppera, test cyklu na linię.
- [ ] Odbiór audio i nagrywania WAV przez MCP (`emulator_control` `audio`, `wav_start`/`wav_stop`) na Kickstarcie 1.3.
- [ ] Efekty rejestrów rastra gęstsze niż co linię albo jawny zapis ograniczenia; decyzja o ECS w roadmapie.

### T06. IBM PC — `pc`

Opis: [chips/machines/pc/README.md](../chips/machines/pc/README.md). Pliki: `PcEmulatorSession.cs`, `PcEmulatorSession.Media.cs`, `EgaAdapter.cs`, `VgaAdapter.cs`, `XtIdeController.cs`.

- [ ] Save state obejmuje EGA/VGA, XT-IDE, dźwięk, LPT i port gier; `saveStatesF5F9` z `partial` na `implemented`.
- [ ] Testy wektorowe 80486 przechodzą w całości; wynik w opisie CPU.
- [ ] Rozruch systemu gościa na profilu `pc486dx2-vga` i na jednym profilu PS/2; zrzut ekranu przez MCP.
- [ ] Skrócenie listy `platformSpecificTodo` z 18 pozycji: każda domknięta albo z jawnym powodem odrzucenia.

### T07. Sharp X68000 — `x68000`

Opis: [x68000.md](../x68000.md). Pliki: `X68000Crtc`, `X68000Bus`, `X68000Machine`.

- [ ] Taktowanie linii CRTC z GPIP4/V-DISP i GPIP7/H-SYNC; test zgodny z X3.
- [ ] Renderowanie glifów CGROM (768 KiB jest lokalnie) zamiast braku tekstu.
- [ ] FDC/DMA i sprite'y; joystick gościa wystawiony jako mapowanie pada hosta.
- [ ] Ścieżka audio (OPM/ADPCM) albo decyzja o braku audio z wpisem w roadmapie i checkliście (`winMm`, `wav` = `missing`).

### T08. NES — `nes`

Opis: [nes/nes.md](../nes/nes.md). Kryteria etapu 1 z planu NES.

- [ ] Zamknięcie listy pominiętych prób z `nes.md` i akceptacja etapu 1 (mappery, timing PPU, APU).
- [ ] `zeroWarningsAndUnitTests` z `partial` na `implemented`.

### T09. Game Boy DMG — `gameboy`

Opis: [game-boy.md](../game-boy.md). Pliki: `WpfApp4.Emu.Machines.GameBoy`, `WpfApp4.Emu.Devices.GameBoy`.

- [ ] Przebieg zgodności CPU i PPU na lokalnych `blargg` i `mooneye`: lista przechodzących testów w opisie maszyny.
- [ ] Kara SCX i FIFO PPU: usunięcie uproszczenia w transferze albo zapis, że różnica jest akceptowana.
- [ ] Wpisanie faktycznego stanu do checklisty (dziś 20/20 `implemented`, opis mówi „częściowo zgodne").

### T10. Sega Mega Drive — `megadrive`

Opis: [megadrive.md](../megadrive.md).

- [x] Obraz kartridża `roms/megadrive/ayther-homebrew-v0.1.0.bin` (MIT/CC0).
- [ ] Dymny start tego obrazu w aplikacji przez MCP: ekran, wejście z pada, zapis `.srm`.
- [ ] Zapisy rejestrów VDP w dokładnej pozycji piksela i budżet slotów DMA; test mid-line.
- [ ] YM2612: tablice rate, algorytmy i detune zamiast przybliżenia sinusoidalnego, z testem widma.
- [ ] Debugger Z80 wystawiony w module.

### T11. Apple Lisa — `applelisa`

Opis: [apple-lisa.md](../apple-lisa.md). ROM jest lokalnie, panel startowy działa; dalsze etapy (kliknięcia, klawiatura, RTC, konteksty MMU, dyskietka, ProFile, audio) prowadzi
[plan uruchomienia systemu na Lisie](2026-12-13-apple-lisa-boot-plan.md) — ten dokument jest właścicielem tematu, a T11 tylko odsyła.

- [x] Boot ROM przyjęty i wykonywany: CPU w ROM-ie pod `$FE00xx`, wektor resetu poprawny.
- [x] Diagnoza (harness poza repo, 2026-12-13): to nie pętla oczekiwania, a **podwójny bus fault i shutdown CPU**. Ostatnia wykonana instrukcja to `TST.B ($FCE00A)` (obszar VIA/klawiatury), po niej CPU staje w `halted=True, shutdown=True` po 345 352 cyklach (~2,4 ramki), ramka pozostaje nietknięta. Wcześniej oba próbniki sprzętowe czytają `$0000` zamiast `$0901` (`$FC8000`) i `$0F00` (`$FE8000`), więc ROM idzie ścieżką awaryjną; suma kontrolna ROM-u (`$FE0000..$FE3FFE`) wychodzi `$C085`, a test zapisu/odczytu deskryptorów MMU przechodzi.
- [x] Mapa wejścia/wyjścia: okno `$FC0000`-`$FFFFFF` dekodowane przed translacją, tryb segmentu z bitów 11–8 SLR (`$0700` RAM, `$0900` I/O, `$0F00` special), impulsy set/clear `$E008`-`$E01F` także od odczytu. Testy `LisaBusTests`, `LisaBootRomTests`.
- [x] Okno `$0000`-`$3FFF`: zapis trafia do RAM-u i przejmuje bajt obrazu ROM-u (bitmapa `_ramTaken`), odczyt oddaje RAM po przejęciu; ROM trzyma tam stos (`A7=$480`). Bez tego pierwszy wyjątek kończył się podwójnym bus faultem i shutdownem.
- [x] Weryfikacja: build 0/0, `AppleLisa.Tests` 25/25, `Modules.AppleLisa.Tests` 2/2, harness 3 M instrukcji bez shutdownu, panel startowy ROM-u w aplikacji (zrzut `applelisa-boot.png`).
- [x] Protokół klawiatury/COPS (`LisaCops.cs`, `LisaKeyboard.cs`): handshake CRDY na PB6, dekodowanie komendy, dostawa bajtu tylko po potwierdzonej komendzie i z zatrzaskiem portu A („bez ACK nie ma zdarzenia"), impuls CA1, `send_text` w sesji modułu. Pętla CA1 to `$FE2DC6-$FE2DD6`; wstrzyknięty znak wyprowadza z niej ROM (test `InjectedKeyLeavesTheCa1Poll`).
- [x] Weryfikacja w aplikacji: `send_text "1"` przyjęty, PC wraca do `$FE2DC6`, ramka **bez zmian** — bo dispatcher ROM-u testuje bit 5 słowa `$02A2` (`BTST #5,($02A2).W` przy `$FE2CA8`) i pomija handler klawisza; bit jest ustawiany w `$FE1A18` i `$FE2624` i w całym obrazie nigdy nie zerowany.
- [ ] Następna bramka: **urządzenie wskazujące** — ten ROM obsługuje panel przez pakiety myszy `[$00,dx,dy]` oraz wartości `$7F/$80/$86/$FF` (sweep 256 kodów: tylko one zmieniają stan, `[$00,$5A,$5A]` przesuwa wskaźnik). Dopiero potem stacja/ProFile, dźwięk i Widget Lisy 2/10. Kryterium: wybór „STARTUP FROM …" wskaźnikiem i zrzut przez MCP.
- [ ] Stacje: napęd dyskietek i ProFile, plus Widget dla `lisa2-10`.
- [ ] Kanał B SCC i taktowanie nadawania na porcie A; `startStopPause` i `cpuRamDebugger` z `partial` na `implemented`.

## Kolejność i koszt

Kolejność według stosunku domkniętej funkcji do kosztu: T01, T05, T04, T02, T03, T08, T09, T10, T06, T07, T11.

| Praca | Model | Uzasadnienie |
| :--- | :--- | :--- |
| T01, manifesty, `.resx`, wiązania XAML, powtarzalne edycje | `mechanic` (Devstral Small) | najtańszy model katalogu, zadania mechaniczne |
| T03, T04, T05, T09, T10 — zgodność układów, wielomodułowe błędy | `debugger` (DeepSeek V4.1 Flash) | tylko tam, gdzie tanie modele gubią kontekst; jedna próba na zadanie |
| T06, T07, T11 — duże bloki funkcji | sesja główna albo `debugger` z gotowym planem | koszt zmierzony, bez eskalacji do modeli GLM |
| build, testy, MCP, zrzuty ekranu | sesja główna | wymaga odczytu i oceny wyniku |

Zakazane w tym planie: modele GLM (`coder`, `explorer`, `verifier`, `analyst`) jako domyślny wykonawca oraz Mistral
Large i Mistral Medium. Sięgamy po nie tylko po to, by domknąć zadanie, którego tańszy model nie ukończył w dwóch próbach.

## Weryfikacja

```powershell
python scripts/rom-readiness.py                     # kod 0 = wszystkie obrazy wolne na miejscu
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test WpfApp4.slnx --no-build --nologo -v minimal
```

Runtime: aplikacja uruchomiona poza piaskownicą, `GET http://127.0.0.1:51923/health`, potem `machines_control` (`add`),
`emulator_control` (`status.screenText`, `set_speed` `unlimited` do czasu POST), `window_control` / `screen_screenshot`
i `machines_control` `remove` w `finally`. Bez zrzutu ekranu zadanie nie jest ukończone.

## Ryzyka

- **Pochodzenie firmware.** `x68000/iplrom.dat` i `cgrom.dat` pochodzą z lokalnego pakietu `archive-v39/keropi`; nie jest to dowód licencji na redystrybucję. Do testów zgody potrzebny jest własny zrzut z Sharp X68000.
- **Minerva pod nazwą JS.** `ql_js.rom` i `ql_mg.rom` to dziś ten sam plik Minerva 1.98. Testy „ROM-u JS" mierzą więc Minerva; przed ogłoszeniem zgodności QDOS potrzebne są zrzuty JS i MG od użytkownika.
- **Brak obrazu systemu = brak pełnej akceptacji OS.** Apple Lisa ma lokalny ROM `boot_h.rom` i potwierdzony panel startowy ROM-u; test końcowy Lisa OS czeka na obraz ProFile.
- **Wersje testów.** Przebiegi zgodności (blargg, mooneye, Lorenz, VICE-testprogs) są opcjonalne; bez zmiennych środowiskowych testy kończą się natychmiast i nie dowodzą niczego.

## Powiązane materiały

- [Roadmapa maszyn](../machines-roadmap.md) — stan funkcji i Definition of Done.
- [Checklista możliwości](../machine-capabilities-checklist.json) — status per kontrakt i `platformSpecificTodo`.
- [Indeks planów](README.md) — pozostałe plany emulacji.
- Zasady pozyskiwania firmware: `roms/68000-test-firmware/README.md` w lokalnym, nieśledzonym drzewie `roms/`
  (obrazy bez licencji na redystrybucję nie są pobierane; zgodność z oryginalnym firmware sprawdza się na własnych zrzutach).
