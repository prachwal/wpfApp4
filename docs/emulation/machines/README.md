# Indeks emulatorów

## Zakres

Indeks obejmuje wszystkie maszyny z checklisty możliwości. Nie ma potwierdzonej maszyny, która zawsze zawodzi przy starcie. Oddzielono start wymagający lokalnego firmware od niezaimplementowanego lub niezweryfikowanego bootu. Brak odnotowanej usterki nie oznacza potwierdzenia pełnej zgodności.

Status sprzętu i ograniczenia pochodzą z roadmapy, checklisty, testów oraz kart źródłowych. Wspólna checklista na kartach dotyczy funkcji aplikacji, nie zgodności sprzętowej.

## Maszyny

| ID | Emulator | Start / boot | Karta |
|---|---|---|---|
| c64 | Commodore 64 | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./c64.md) |
| amstrad | Amstrad CPC | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./amstrad.md) |
| msx | MSX1 | Domyślny C-BIOS uruchamia się; inne profile BIOS-u nie mają potwierdzonego testu startu. | [Karta](./msx.md) |
| zxspectrum | ZX Spectrum | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./zxspectrum.md) |
| kaypro | Kaypro II / 4 | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./kaypro.md) |
| atari800 | Atari 800 / 800XL | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./atari800.md) |
| console6502 | 6502 Console | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./console6502.md) |
| apple1 | Apple I | Woz Monitor/ACI oraz Krusader są testowane z ROM-ami; Krusader wymaga 16 KB RAM. MiniMonitor jest wbudowany. | [Karta](./apple1.md) |
| cpm | CP/M | CP/M-lite ma CCP/BDOS po stronie hosta; nie bootuje z obrazu dysku ani oryginalnego BIOS-u. | [Karta](./cpm.md) |
| trs80 | TRS-80 Model I | Level II 1.2/1.3 oraz NEWDOS/80 są zweryfikowane; Level II 1.4 nie jest obsługiwany. | [Karta](./trs80.md) |
| vic20 | Commodore VIC-20 | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./vic20.md) |
| plus4 | Commodore Plus/4, C16, C116 | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./plus4.md) |
| pet | Commodore PET | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./pet.md) |
| pc | IBM PC 5150 / XT 5160 | Start zależy od BIOS-u i profilu. GLaBIOS dochodzi do komunikatu braku dysku; test MS-DOS z BIOS-em Bochs jest warunkowy. ... | [Karta](./pc.md) |
| console68000 | 68000 Console | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./console68000.md) |
| sinclairql | Sinclair QL | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./sinclairql.md) |
| macintosh | Apple Macintosh Classic | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./macintosh.md) |
| atarist | Atari ST | Wymaga lokalnego TOS/EmuTOS 192 KiB. EmuTOS GEM uruchomiono; oryginalny TOS nie jest zweryfikowany. | [Karta](./atarist.md) |
| megadrive | Sega Mega Drive / Genesis | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./megadrive.md) |
| applelisa | Apple Lisa | Test końcowy Lisa OS czeka na obraz ProFile; nie ma w repo obrazu systemu do pełnej akceptacji. | [Karta](./applelisa.md) |
| amiga | Commodore Amiga 500 | Wymaga lokalnego Kickstartu. Workbench 1.3 uruchomiono ręcznie z ADF; brak automatycznego testu bootu. | [Karta](./amiga.md) |
| x68000 | Sharp X68000 | IPL i CGROM można wskazać w aplikacji; boot Human68k i zgodność ROM-ów nie są zweryfikowane. | [Karta](./x68000.md) |
| gameboy | Nintendo Game Boy DMG | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./gameboy.md) |
| nes | Nintendo Entertainment System | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./nes.md) |
| zx80 | Sinclair ZX80 | Wymaga lokalnego ROM-u roms/zx80/zx80.rom; test startu pomija się, gdy pliku brakuje. | [Karta](./zx80.md) |
| zx81 | Sinclair ZX81 | Start z lokalnym roms/zx81/zx81.rom jest testowany; test pomija się, gdy ROM-u brakuje. | [Karta](./zx81.md) |

## Niepełna checklista funkcji aplikacji

Poniższe maszyny mają pozycje częściowe lub brakujące we wspólnym standardzie aplikacji. To nie jest ocena zgodności sprzętowej.

| Emulator | Częściowe | Brak | Karta |
|---|---:|---:|---|
| IBM PC 5150 / XT 5160 | 2 | 0 | [Karta](./pc.md) |

Debugger PC odczytuje pamięć fizyczną do limitu CPU (XT 20-bit, 286 24-bit, 386/486 32-bit) bez zawijania adresu. Listing 8088/286 zachowuje pełny adres fizyczny; cel skoku względnego jest liniowy, ponieważ sam adres nie określa bazy CS. 8088 ma dekoder instrukcji; 80286 obejmuje też PUSHA/POPA, BOUND/ARPL, wejścia/wyjścia łańcuchowe, przesunięcia z natychmiastem oraz grupy systemowe 0F 00/01, LAR, LSL, LOADALL i CLTS. 386/486 dekoduje popularne instrukcje całkowitoliczbowe, prefiksy 16/32-bitowe i adresowanie ModRM/SIB. Dekoder rozpoznaje obsługiwane instrukcje x87 D8–DF, w tym warianty 387. Rozróżnia instrukcje systemowe 386/486 i CPUID w DX2. Uzupełniono też skoki dalekie, stos, porty, przesunięcia, łańcuchy i grupy ALU. Dla dowolnego adresu fizycznego przyjmuje tryb 16-bitowy. Listing 8088/286 zachowuje pełny adres fizyczny; cel skoku względnego jest liniowy bez znanej bazy CS. Dekoduje też skoki dalekie, stos, porty, przesunięcia, łańcuchy i grupy ALU. Pełne dekodowanie 286/386/486 pozostaje otwarte.

Save state PC obsługuje XT-IDE (z wymaganiem tego samego obrazu dysku), port gier, XT EGA/VGA, MCGA, Covox, samodzielny AdLib YM3812, Sound Blaster 2.0, XT 8087 i podgląd drukarki LPT bez przypiętego pliku, w tym 8 MHz resztę zegara dla MCGA. VGA zachowuje stan EGA i DAC; test sprawdza tryb 13h. Drukarka zachowuje bufor podglądu, ale konfiguracja zapisująca bezpośrednio do pliku odmawia migawki. Karty dźwiękowe wymagają bazowego zegara XT; kolejka próbek wyjściowych jest czyszczona po odtworzeniu. Sound Blaster odmawia zapisu podczas nagrywania ADC i przy oczekujących próbkach wejściowych. Migawka AT obejmuje stałe profile pc5170-ega i pc5170-vga (2 MiB, 6 MHz) bez dodatkowych kart, z 80287 lub bez niego. Zapis i odczyt EGA sprawdzono w aplikacji przez MCP. Migawka zachowuje CPU, RAM, EGA/VGA, kontrolery, stan 80287 i oczekujące wejście klawiatury; wymaga tego samego BIOS-u i, jeśli jest zamontowany, ROM-u wideo. WD1003 wymaga tego samego obrazu raw z pasującą ścieżką, geometrią i wersją pliku. Bazowe profile pc386-vga, pc486sx-vga, pc486dx-vga i pc486dx2-vga zapisują stan wersji 3 przy RAM do 64 MiB i zegarach bazowych, wraz z ATAPI i 80387, jeśli jest obecny. ATAPI sprawdza SHA-256 zamontowanej płyty. Migawka obejmuje przydzielone strony RAM powyżej 16 MiB. Dodatkowe karty pozostają nieobsługiwane. Zapis i odczyt 486DX2 sprawdzono przez MCP.


## Znane warunki i luki bootowania

- **ZX80** — lokalny ROM wymagany; bez niego test jest pomijany.
- **CP/M** — obecny wariant hostowy nie bootuje z obrazu dysku ani BIOS-u.
- **Amiga 500** — wymaga lokalnego Kickstartu.
- **X68000** — wymaga lokalnego IPL; boot Human68k nie jest zaimplementowany lub zweryfikowany.
- **Apple Lisa** — akceptacja Lisa OS czeka na obraz ProFile.
- **PC/XT/AT/386/486** — start zależy od BIOS-u; boot gościa na 386/486 pozostaje do weryfikacji.
- **Atari ST** — wymaga TOS/EmuTOS; potwierdzono EmuTOS, nie oryginalny TOS.
- **MSX1** — C-BIOS startuje; inne profile czekają na akceptację.
- **TRS-80 Model I** — Level II 1.2/1.3 i NEWDOS/80 zweryfikowane; Level II 1.4 nieobsługiwane.
- **Apple I** — testy Woz/ACI/Krusader wymagają ROM-ów; Krusader wymaga 16 KB RAM.
- **ZX81** — test startu zależy od lokalnego ROM-u.

Pozostałe maszyny nie mają zgłoszonego ogólnego błędu startu; ich dokładny status bootu jest tu nieustalony.

## Najważniejsze jawnie opisane różnice sprzętowe

To skrót najistotniejszych luk z kart źródłowych; pozostałe wyjątki i ograniczenia są na kartach poszczególnych maszyn.

| Emulator | Braki lub uproszczenia |
|---|---|
| [PC](./pc.md) | Niepełne save states, debugger i obsługa peryferiów zależna od profilu; boot gościa 386/486 do potwierdzenia. |
| [X68000](./x68000.md) | Jest przybliżony rdzeń PCM YM2151/OPM z WinMM i WAV; brak modulacji operatorów, obwiedni, timerów, ADPCM, tekstu z CGROM, FDC/DMA, obiektów sprite i bootu Human68k; timing CRTC niepełny. |
| [Amiga 500](./amiga.md) | Brak ECS i arbitrażu slotów DMA dla Blittera i sprite. |
| [Mega Drive](./megadrive.md) | YM2612, arbitraż DMA, zapis rastrowy i IRQ VBlank są uproszczone lub brakujące. |
| [Game Boy](./gameboy.md) | Częściowe timing CPU/PPU; brak obsługi CGB. |
| [ZX Spectrum](./zxspectrum.md) | Niepełne profile i nośniki; niezweryfikowane Microdrive dla +2, TR-DOS tylko do odczytu, ograniczenia Timex. |
| [CP/M](./cpm.md) | CCP/BDOS działa po stronie hosta; brak pełnego bootu z obrazu i części wywołań BDOS. |
| [TRS-80 Model I](./trs80.md) | Audio portu `$FF` jest przybliżone; ograniczenia napędów, rozszerzeń i save state; Level II 1.4 nieobsługiwane. |
| [Commodore PET](./pet.md) | IEEE-488 jest HLE, a część formatów/nośników tylko do odczytu. |
| [VIC-20 i Plus/4](./vic20.md) | Brak dokładnej emulacji 1541/Exact; napęd działa przez HLE. |

Pełny zakres oraz pozostałe luki sprzętowe opisują karty indywidualne i roadmapa.

## Status checklist

- [x] Gotowe — tak oznaczono funkcję aplikacji w pliku JSON.
- [ ] Częściowe albo brak — funkcja nie jest kompletna według JSON.
- [x] Nie dotyczy — kryterium nie ma zastosowania do tej maszyny.
- Różnice sprzętowe wymieniono osobno na kartach.
