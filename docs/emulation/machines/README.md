# Indeks emulatorów

## Zakres

Indeks obejmuje wszystkie maszyny z checklisty możliwości. Nie ma potwierdzonej maszyny, która zawsze zawodzi przy starcie. Oddzielono start wymagający lokalnego firmware od niezaimplementowanego lub niezweryfikowanego bootu. Brak odnotowanej usterki nie oznacza potwierdzenia pełnej zgodności.

Status sprzętu i ograniczenia pochodzą z roadmapy, checklisty, testów oraz kart źródłowych. Wspólna checklista na kartach dotyczy funkcji aplikacji, nie zgodności sprzętowej.

Rdzeń [RCA CDP1802](../chips/processors/cdp1802/README.md) jest dostępny jako biblioteka i udostępnia wspólne kontrakty procesora, debuggera, snapshotu i magistral. Maszyna z modułem WPF nie została jeszcze dodana.

## Maszyny

| ID | Emulator | Start / boot | Karta |
|---|---|---|---|
| c128 | Commodore 128 | Wymaga lokalnych ROM-ów; start rzeczywistych ROM-ów niepotwierdzony. | [Karta](./c128.md) |
| c64 | Commodore 64 | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./c64.md) |
| amstrad | Amstrad CPC | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./amstrad.md) |
| msx | MSX1 | Domyślny C-BIOS uruchamia się; inne profile BIOS-u nie mają potwierdzonego testu startu. | [Karta](./msx.md) |
| msx2 | MSX2 | C-BIOS MSX2 sprawdzony testem startu. | [Karta](./msx2.md) |
| zxspectrum | ZX Spectrum | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./zxspectrum.md) |
| kaypro | Kaypro II / 4 | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./kaypro.md) |
| atari800 | Atari 800 / 800XL | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./atari800.md) |
| console6502 | 6502 Console | Brak zgłoszonej usterki startu; pełna zgodność bootu niepotwierdzona. | [Karta](./console6502.md) |
| console1802 | CDP1802 Console | Maszyna szkoleniowa (bez wzorca sprzętowego); boot i echo zweryfikowane testami. | [Karta](./console1802.md) |
| apple1 | Apple I | Woz Monitor/ACI oraz Krusader są testowane z ROM-ami; Krusader wymaga 16 KB RAM. MiniMonitor jest wbudowany. | [Karta](./apple1.md) |
| apple2 | Apple II | Częściowy rdzeń z 48 KiB RAM i szyną slotów; brak WPF, ROM-u i wyjścia obrazu. | [Karta](./apple2.md) |
| apple2e | Apple IIe | WDC 65C02, 128 KiB Main+Aux RAM, 40/80-kolumn, MouseText, Double Lo-Res/Hi-Res, sloty 1–7. | [Karta](./apple2e.md) |
| cpm | CP/M | CP/M-lite ma CCP/BDOS po stronie hosta; nie bootuje z obrazu dysku ani oryginalnego BIOS-u. | [Karta](./cpm.md) |
| trs80 | TRS-80 Model I | Level II 1.2/1.3 oraz NEWDOS/80 są zweryfikowane; Level II 1.4 nie jest obsługiwany. | [Karta](./trs80.md) |
| coco | TRS-80 Color Computer / Dragon 32 | Kaseta, dysk i peryferia wymagają odbioru z ROM-ami. | [Karta](./coco.md) |
| oric | Tangerine Oric | Kaseta, Microdisc, drukarka i opcjonalny port szeregowy. | [Karta](./oric.md) |
| creativision | VTech CreatiVision | Obsługa peryferiów kasety i I/O pozostaje do wdrożenia. | [Karta](./creativision.md) |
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

Wszystkie kryteria funkcji aplikacji mają status gotowe. Zgodność sprzętową i ograniczenia startu opisują osobne sekcje.

Debugger PC dekoduje instrukcje 8088–80486 i x87 z uwzględnieniem modelu CPU. Bieżący PC używa rozmiaru segmentu kodu i tłumaczenia stronicowania 386/486. Dla pozostałych adresów domyślny rozmiar to 16 bitów; MCP pozwala wybrać 16 lub 32 przez codeBitness. Odczyt RAM jest fizyczny i kończy się na granicy przestrzeni CPU. Breakpointy zachowują IP lub EIP.

F5/F9 zapisuje CPU, RAM i stan urządzeń dla konfiguracji PC XT, AT, 386 i 486, także profili użytkownika. Migawka obejmuje kolejki ADC, kasetę, COM, LPT i NE2000. Odtworzenie wyłącza zgodę na sieć, odłącza zewnętrzny port szeregowy i plik drukarki. Wymaga zgodnych ROM-ów i zamontowanych obrazów dysków. Zawartość plików hosta pozostaje poza migawką. Zapis czeka na zakończenie polecenia FDC do jednej sekundy emulowanego czasu.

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
| [PC](./pc.md) | Obsługa peryferiów zależna od profilu; boot gościa 386/486 do potwierdzenia. |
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
