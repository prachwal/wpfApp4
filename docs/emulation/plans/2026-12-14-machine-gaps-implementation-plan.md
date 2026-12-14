# Plan nadrzędny uzupełnienia luk emulatorów

## Cel i zakres

Ustalić kolejność prac nad brakami we wszystkich 26 emulatorach, rozdzielając trzy niezależne pytania: czy funkcja aplikacji jest dostępna, jak wiernie odwzorowano sprzęt oraz czy start zweryfikowano na wymaganym firmware/nośniku. Dokument wskazuje źródła prawdy i bramki dla późniejszych, ograniczonych zadań implementacyjnych; nie zastępuje kart maszyn ani planów szczegółowych.

Poza zakresem są deklaracje pełnej zgodności całych maszyn oraz automatyczne pozyskiwanie firmware. CGB, ECS, PCI, Mega-CD i 32X pozostają poza planem, zgodnie z obecnym zakresem roadmapy.

## Stan

Plan. Aktualizacja: 2026-12-14. Zakres maszyn i definicję ukończenia utrzymuje [roadmapa](../machines-roadmap.md), kontrakty aplikacji — [checklista możliwości](../machine-capabilities-checklist.json), a statusy i rozpoznane ograniczenia — [indeks kart maszyn](../machines/README.md) oraz karty indywidualne.

## Założenia projektowe

- Status `implemented` w checkliście aplikacji oznacza spełnienie danego kryterium aplikacyjnego. Nie oznacza zgodności cyklowej ani kompletności modelu sprzętu.
- Brak lokalnego ROM-u/nośnika, pominięty test i niezaimplementowana funkcja to różne stany. Pominięcie testu z powodu braku lokalnego firmware nie jest zaliczeniem testu.
- Każdy fakt o działającym zachowaniu musi wskazywać dowód: test, przebieg w aplikacji/MCP albo jawnie określone źródło dokumentacyjne. Zrzuty użytkownika pozostają lokalne.
- Jedno zadanie implementacyjne obejmuje jeden pionowy zakres: zachowanie, test regresyjny, punkt obserwacji w runtime i aktualizację właściwej karty/checklisty. Zadania wielomodułowe dzieli się według wspólnej zależności i osobnych kryteriów.

## Kolejność etapów

| Etap | Priorytet i wynik | Zależności / bramka ukończenia |
|---|---|---|
| G0 — spójny rejestr | Zsynchronizować karty, checklistę JSON, roadmapę oraz istniejące plany. Oznaczyć każdą lukę jako aplikacyjną, sprzętową albo weryfikacyjną; wykrywać sprzeczne statusy i nieaktualne twierdzenia. | Najpierw aktualizować dokument będący źródłem faktu, potem indeksy. Nie zmieniać statusu funkcji na podstawie samego opisu roadmapy. |
| G1 — bramki startu | Dla każdego profilu wymagającego ROM-u/media zapisać wymagane pliki, test/powód pominięcia, oczekiwany prompt/ekran i wynik. Priorytet: potwierdzenia niezweryfikowanych profili 386/486 i PS/2, profile BIOS MSX, start ACSI Atari ST, Human68k X68000 oraz pełny Lisa OS po dostarczeniu obrazu ProFile. | Lokalny firmware jest warunkiem testu, nie zależnością kodu. Brak pliku daje status „zablokowane lokalnym zasobem”; automatyczne testy otwartego firmware powinny nadal działać w CI. Dla UI/bootu wymagany MCP i zrzut ekranu. |
| G2 — kompletność aplikacji | Domykać brakujące/niepełne pozycje checklisty jako pojedyncze zakresy. Najpierw wspólne mechanizmy wykorzystywane przez wiele modułów (np. lokalizacja i widok debuggera), następnie odosobnione braki, m.in. audio TRS-80 i obsługa per-machine wymieniona na kartach Lisa, X68000, PC i Amigi. | Ustalić właściciela kontraktu i wszystkie korzystające moduły przed zmianą wspólnej abstrakcji. Budować projekty właściciela i uruchamiać odpowiadające im projekty testowe. Dla zmian XAML/DataContext/visibility: sprawdzić widok w działającej aplikacji i zachować zrzut. |
| G3 — krótkie pionowe ścieżki maszyny | Ukończyć ograniczone scenariusze użytkowe: wybór startu Lisa wskaźnikiem → test z lokalnym obrazem → obserwacja MCP; boot gościa PC na wybranych profilach → ekran i test regresyjny; uruchomienie obrazu testowego Mega Drive → wejście/pad i zapis SRAM. | Funkcje wymagane do scenariusza muszą być gotowe wcześniej. Brak legalnego lub dostępnego obrazu systemowego jawnie blokuje tylko odbiór tego scenariusza; testy jednostkowe i otwarte obrazy testowe pozostają niezależne. |
| G4 — zgodność sprzętowa o największym wpływie | Pracować na jednym mierzalnym podsystemie na zadanie: Amiga arbitraż DMA; Mega Drive YM2612/VDP/DMA; X68000 CRTC/CGROM/FDC; Game Boy testy CPU/PPU; NES mappery/timing; PC wektory CPU i peryferia. | Każde zadanie musi wskazać specyfikację lub referencyjny przebieg, osobny projekt testowy i test rozróżniający stare od nowego zachowania. Uproszczenia czasowe w pętli emulacji wymagają pomiaru wydajności i braku alokacji na cykl. Szczegółowe kolejności i istniejące podzadania pozostają w planach rodzinnych/maszyn. |
| G5 — pozostałe nośniki, modele i udokumentowane różnice | Rozpatrzyć pozostałe pozycje z kart według wartości użytkowej i dostępności wiarygodnego materiału referencyjnego. Każdą różnicę albo domknąć, albo jawnie zaakceptować/odrzucić z uzasadnieniem w karcie i roadmapie. | Nie rozpoczynać implementacji „pełnej zgodności” bez konkretnego zachowania, profilu oraz źródła oczekiwanego wyniku. |

G0 jest warunkiem wiarygodnego backlogu. G1 i G2 można prowadzić niezależnie po G0. G3 zależy tylko od funkcji potrzebnych danemu scenariuszowi. G4 może ruszyć równolegle dla niezależnych układów, ale każdy blok ma własny zakres i odbiór. G5 jest ciągłym backlogiem po tych bramkach, nie deklaracją, że wszystkie emulatory mają osiągnąć pełną zgodność.

## Zasady przygotowania zadania dla implementacji

Przed przekazaniem zadania należy wskazać:

1. ID maszyny/układu oraz dokładny objaw i zakres, z odnośnikiem do karty i planu szczegółowego.
2. Produkcyjny `.csproj` i bezpośrednio odpowiadający mu projekt `*.Tests.csproj`; dodatkowe projekty tylko dla rzeczywistych zależności zadania.
3. Test regresyjny, oczekiwane zachowanie oraz źródło referencyjne. W przypadku ROM-u: ścieżkę lokalną, licencję/pochodzenie i zachowanie testu, gdy plik nie istnieje.
4. Kryterium uruchomienia w runtime/MCP, jeśli zmiana wpływa na widoczną lub sterowalną funkcję; do zmian UI także zrzut ekranu.
5. Zakres aktualizacji dokumentacji: karta, checklista, roadmapa i ewentualny plan szczegółowy.

Zadanie kończy się po ukierunkowanym buildzie i testach właściwych projektów, przejściu wymaganych testów runtime oraz aktualizacji tych źródeł. Testy niezwiązanych maszyn nie są uruchamiane jako część wąskiego zadania; pełna macierz jest potrzebna przy zmianie wspólnego kontraktu lub szerokiej integracji.

## Istniejące plany szczegółowe

- [Częściowe maszyny](2026-12-13-finish-partial-machines.md) — zadania T01–T11 i ROM readiness dla wskazanej grupy.
- [Rodzina PC](pc/README.md) — profile, karty i uzupełnienia PC.
- [Maszyny 68000](m68000/README.md) — plany poszczególnych maszyn.
- [Game Boy](2026-12-11-game-boy-plan.md) oraz [NES](../nes/README.md) — testy zgodności i podsystemy konsol.
- [Apple Lisa](2026-12-13-apple-lisa-boot-plan.md) — dalsze etapy bootu i urządzeń Lisa.

Ten dokument ustala priorytety przekrojowe; szczegółowy plan maszyny pozostaje nadrzędny dla technicznego rozbicia jej implementacji.

## Zrealizowane

- **2026-12-14 — NES, bramka jakości aplikacji:** projekty urządzeń, maszyny i modułu zbudowały się bez ostrzeżeń; odpowiadające testy zakończyły się odpowiednio 267/0/0, 68/139/0 i 9/0/0 (zaliczone/pominięte/niezaliczone). Pominięte testy zależne od zewnętrznych ROM-ów pozostały jawnie pominięte. Status `zeroWarningsAndUnitTests` w checkliście zmieniono na `implemented`; nie zmienia to otwartych braków zgodności sprzętowej opisanych w [karcie NES](../machines/nes.md).
- **2026-12-14 — MSX, lokalizacja tytułu debuggera:** tytuł korzysta ze wspólnego formatu Z80 EN/PL i odświeża się po zmianie języka; test modułu sprawdza oba kierunki przełączenia. Usunięto wyłącznie zamkniętą uwagę z checklisty; uwagi o drukarce i BIOS-ach pozostają otwarte.
- **2026-12-14 — Kaypro, lokalizacja tytułu debuggera:** tytuł korzysta ze wspólnego formatu Z80 EN/PL i odświeża się po zmianie języka; test modułu sprawdza oba kierunki przełączenia. Usunięto wyłącznie zamkniętą uwagę; uwagi o RS-232 i drukarce pozostają otwarte.
- **2026-12-14 — Atari 800, lokalizacja:** tytuł debuggera MOS 6502 i status resetu korzystają z zasobów EN/PL; test modułu sprawdza przełączanie języka i komunikat resetu. Pozostałe braki nośników, FujiNet i drukarki pozostają otwarte.
- **2026-12-14 — TRS-80 Model I, audio aplikacji:** wyjście portu `$FF` generuje przybliżone mono PCM i trafia do WinMM z ustawieniami użytkownika. Testy: maszyna 81/81, moduł 27/27; pomiar Release best-of-five pokazuje 8,309→8,358 ms przy wyłączonym audio oraz 13,503 ms z audio, bez alokacji na wątku emulacji. Fizyczny odsłuch WinMM pozostaje niezweryfikowany; WAV nie dotyczy.
- **2026-12-14 — ZX Spectrum, lokalizacja aplikacji:** tytuł debuggera, statusy kasety, etykiety F5/F9 i joysticka, filtry okien oraz powody niedostępności rozszerzeń korzystają z zasobów EN/PL. Testy regresyjne lokalizacji i filtrów 3/3; pełny projekt testowy zbudował się, ale przebieg nie zwrócił raportu końcowego i został zatrzymany.
- **2026-12-14 — VIC-20, Plus/4 i PET, checklista CRT:** skorygowano nieaktualny status. Wszystkie trzy ViewModel-e korzystają ze wspólnego `RasterMachineViewModel` implementującego `IEmulatorDisplayOptions`, a widok rasterowy zawiera regulacje obrazu. Test `DisplayOptions_AreKeptPerCopy_AndComeBackAfterARestart` zaliczony 1/1; weryfikuje zachowanie instancji VIC-20.
- **2026-12-14 — 68000 Console, checklista debuggera:** rozdzielono debugger aplikacji od monitora w ROM-ie gościa. Debugger wspólny ma odczyt pamięci, deasemblację i breakpointy; test modułu `DebuggerCanInspectMemoryAndToggleBreakpoints` zaliczony 1/1. Stały adres komend D/G/M/? pozostaje ograniczeniem firmware.
- **2026-12-14 — Sinclair QL, debugger CPU/RAM:** potwierdzono wspólny debugger dla 68008-compatible core: rejestry, deasemblacja, pamięć i breakpointy; limit mapy debuggera to 1 MiB. Nowy test integracyjny i cały projekt modułu zaliczone (83/83). Status CRT pozostaje częściowy z powodu niezweryfikowanej korekcji PAR/4:3.
- **2026-12-14 — Macintosh, debugger CPU/RAM:** potwierdzono debugger 68000 w widoku Macintosh: rejestry, deasemblacja, pamięć i breakpointy. Nowy test integracyjny przechodzi 1/1, cały projekt modułu 16/16.
- **2026-12-14 — Atari ST, debugger i bramka jakości:** debugger aplikacyjny 68000 obejmuje rejestry, deasemblację, pamięć i breakpointy; test integracyjny przechodzi 1/1, cały moduł 14/14. Testowy build projektu nie zgłosił ostrzeżeń, więc oba statusy checklisty są teraz potwierdzone.
- **2026-12-14 — Atari ST, klawiatura i pasek poleceń:** hostowe klawisze trafiają do IKBD, a wspólne polecenie tekstowe obsługuje `TypeText`; nowy test integracyjny wraz z testami klawiatury i cały moduł zaliczone (15/15). Checklista aplikacji Atari ST jest kompletna.

- **2026-12-14 — Macintosh, klawiatura aplikacji:** dodano mapowanie hostowych keydown/keyup do kodów M0110/M0110A z testem integracyjnym dla Shift, A i zwalniania wspólnego modyfikatora; silnik 119/119 i moduł 21/21. Checklista klawiatury aplikacji jest kompletna; CRT 4:3 pozostaje otwarte.
- **2026-12-14 — Apple Lisa, klawiatura aplikacji:** hostowe klawisze, modyfikatory i strzałki trafiają do kolejki COPS jako zdarzenia key-down/key-up; nowy test zsyntetyzowanym 16 KiB ROM-em sprawdza bajty kolejki, cały projekt modułu 22/22. Status klawiatury aplikacji zmieniono na `implemented`.
- **2026-12-14 — Sharp X68000, hostowy gamepad:** wybrany slot gamepada korzysta z zapisanego profilu `joystick-1btn` i steruje portem 1 PPI; port 2 pozostaje dostępny przez MCP. Test całego modułu 5/5 używa syntetycznego IPL i sprawdza mapowanie oraz zwolnienie po odłączeniu.

## Powiązane materiały

- [Indeks planów](README.md)
- [Indeks 26 kart maszyn](../machines/README.md)
- [Roadmapa maszyn](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
