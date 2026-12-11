# Dokumentacja WpfApp4

Dokumentacja jest podzielona według celu: orientacja w projekcie, działające funkcje emulacji, śledzenie migracji oraz materiały rozwojowe.

## Mapa

| Obszar | Zawartość | Punkt wejścia |
|---|---|---|
| Architektura | Warstwy, projekty i zależności rozwiązania | [architecture.md](architecture.md) |
| Emulacja | Inwentarz maszyn, sprzęt, urządzenia, nośniki, sieć i zgodność | [machines-roadmap.md](emulation/machines-roadmap.md) |
| Konsola 68000 | Mapa pamięci, uruchamianie i ograniczenia maszyny | [console68000.md](emulation/console68000.md) |
| Sinclair QL | Profile, wideo ZX8301, IPC, Microdrive i ograniczenia | [sinclair-ql.md](emulation/sinclair-ql.md) |
| Macintosh Classic | Stan emulacji, mapa MVP i ograniczenia | [macintosh-classic.md](emulation/macintosh-classic.md) |
| Atari ST | Profile, Shifter, MFP, YM2149, IKBD, DMA i ograniczenia | [atari-st.md](emulation/atari-st.md) |
| Sega Mega Drive / Genesis | Magistrala, VDP, kontrolery, audio i ograniczenia | [megadrive.md](emulation/megadrive.md) |
| Apple Lisa | MMU, magistrala, framebuffer i ograniczenia | [apple-lisa.md](emulation/apple-lisa.md) |
| Commodore Amiga 500 | OCS PAL baseline, pamięć, CIA, wideo i ograniczenia | [amiga.md](emulation/amiga.md) |
| Układy i podzespoły emulowane | Indeks dokumentacji per układ, zakres implementacji i luki | [chips/](emulation/chips/README.md) |
| Sharp X68000 | CZ-600C resetowy overlay, RAM/SRAM i bitmapowe TVRAM | [x68000.md](emulation/x68000.md) |
| Migracja | Audyty i zadania przenoszenia funkcji z poprzedniego repozytorium | [import/README.md](import/README.md) |
| Rozwój | Specyfikacje i plany implementacji | [development/](development/) |
| Wzorce dokumentów | Minimalny szablon i reguły utrzymania | [documentation-standard.md](documentation-standard.md) |
| Audyt i plan porządkowania | Zakres obecnych treści i brakujące działy | [documentation-audit.md](documentation-audit.md) |
| MCP | Porównanie tematów dokumentacji z interfejsem runtime MCP | [mcp-coverage.md](mcp-coverage.md) |

## Dokumenty emulacji

- Dokumentacja funkcji i urządzeń pozostaje w `emulation/` i jest grupowana według tematu, np. [drukarki](emulation/printers.md), [sieć](emulation/ne2000.md) i [szeregowy BBS](emulation/serial-bbs.md).
- Projekty techniczne opisujące konkretną funkcję pozostają obok jej dokumentacji i są wyraźnie oznaczone jako projekty.
- Plany implementacji są w [emulation/plans/](emulation/plans/), w tym [plan drukarek](emulation/plans/printers/README.md), [plan implementacji Motorola 68000](emulation/plans/2026-12-07-cpu-m68000-plan.md), [plany maszyn 68000](emulation/plans/m68000/README.md), [plan układów 68000](emulation/plans/2026-12-09-m68000-chips/README.md) [plan dem i testerów układów](emulation/plans/2026-12-10-chip-demos/README.md) [plan momentu próbkowania IRQ i NMI w CPU 6502/6510](emulation/plans/2026-12-10-cpu6510-interrupt-timing.md) oraz [projekt NES/Famicom](emulation/plans/2026-12-11-nes-design.md) i [plan etapu 1 NES](emulation/plans/2026-12-11-nes-etap1-rdzen-plan.md).
- Inwentarz i checklisty pozostają bezpośrednio w `emulation/`, ponieważ są wspólnym indeksem dla wielu maszyn.

## Zasada utrzymania

Przy dodawaniu dokumentu wybierz jeden obszar z mapy i zastosuj [standard dokumentacji](documentation-standard.md). Dokumentacja opisująca zachowanie produktu powinna wskazywać interfejs MCP, jeśli istnieje; braki i ograniczenia są rejestrowane w macierzy MCP.
