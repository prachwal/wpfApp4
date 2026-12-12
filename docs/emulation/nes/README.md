# Nintendo Entertainment System — indeks dokumentacji

## Dokumenty

| Temat | Dokument | Stan |
|---|---|---|
| Co działa dziś: profile, obsługa, MCP, testy ROM, ograniczenia | [nes.md](nes.md) | obowiązuje |
| Projekt maszyny i etapy | [specs/2026-12-11-nes-design.md](specs/2026-12-11-nes-design.md) | projekt |
| Etap 1: rdzeń | [plans/2026-12-11-nes-etap1-rdzen-plan.md](plans/2026-12-11-nes-etap1-rdzen-plan.md) | plan w toku |
| Kartridże: zasady wspólne | [plans/cartridges/00-common.md](plans/cartridges/00-common.md) | plan |

## Kartridże

Obsługiwane dziś: NROM (0), UxROM (2), CNROM (3), AxROM (7) oraz wszystkie płytki z tabeli; ograniczenia opisuje [nes.md](nes.md).

Wszystkie plany wykonano 2026-12-12. „ROM-y” to liczba obrazów tego typu w lokalnym `roms/nes`. Pochodzenie pobranych testów i brakujące opisuje [lista źródeł](plans/cartridges/00-common.md#źródła-brakujących-rom-ów-testowych).

| Nr | Typ | Mapper | ROM-y | Sprawdzone | Plan |
|---:|---|---|---:|---|---|
| 01 | MMC1 | 1 | 32 | ROM-y, Holy Mapperel | [01-mmc1.md](plans/cartridges/01-mmc1.md) |
| 02 | MMC3 | 4 | 28 | ROM-y (bez czasu linii #3), Holy Mapperel | [02-mmc3.md](plans/cartridges/02-mmc3.md) |
| 03 | Color Dreams | 11 | 6 | Holy Mapperel | [03-color-dreams.md](plans/cartridges/03-color-dreams.md) |
| 04 | BNROM / NINA-001 | 34 | 3 | Holy Mapperel (BNROM); NINA tylko test jednostkowy | [04-bnrom-nina001.md](plans/cartridges/04-bnrom-nina001.md) |
| 05 | Action 53 | 28 | 4 | Holy Mapperel | [05-action53.md](plans/cartridges/05-action53.md) |
| 06 | VRC2 | 22 | 1 | test jednostkowy | [06-vrc2.md](plans/cartridges/06-vrc2.md) |
| 07 | MMC5 | 5 | 5 | testy jednostkowe | [07-mmc5.md](plans/cartridges/07-mmc5.md) |
| 08 | MMC2 | 9 | 1 | Holy Mapperel | [08-mmc2.md](plans/cartridges/08-mmc2.md) |
| 09 | MMC4 | 10 | 2 | Holy Mapperel | [09-mmc4.md](plans/cartridges/09-mmc4.md) |
| 10 | VRC4 | 21, 23, 25 | 0 | testy jednostkowe | [10-vrc4.md](plans/cartridges/10-vrc4.md) |
| 11 | FME-7 / 5B | 69 | 10 | Holy Mapperel; dźwięk nieodsłuchany | [11-fme7.md](plans/cartridges/11-fme7.md) |
| 12 | VRC6 | 24, 26 | 4 | `vrc6test`; dźwięk nieodsłuchany | [12-vrc6.md](plans/cartridges/12-vrc6.md) |
| 13 | Namco 163 | 19 | 2 | testy jednostkowe; dźwięk nieodsłuchany | [13-namco163.md](plans/cartridges/13-namco163.md) |
| 14 | VRC7 | 85 | 5 | testy jednostkowe; bez dźwięku FM | [14-vrc7.md](plans/cartridges/14-vrc7.md) |
| 15 | Nietypowe obrazy | 0, 7 | 3 | testy jednostkowe | [15-unusual-images.md](plans/cartridges/15-unusual-images.md) |

Kolejność: najpierw typy z automatycznym werdyktem, potem proste układy sprawdzane na ekranie, na końcu te z dźwiękiem rozszerzeń. Różni się od [etapów projektu](specs/2026-12-11-nes-design.md) w jednym: mappery 11, 34 i 28 (w projekcie etap 4) idą wcześniej, bo są małe i mają lokalne obrazy.

Poza tymi planami: format UNIF (etap 2), Famicom Disk System i NSF (etap 3), pozostałe mappery (etap 4).

## Kod

Kod leży w projektach według warstw [architektury](../../architecture.md), nie w tym katalogu.

| Warstwa | Projekt | Testy |
|---|---|---|
| Układy i mappery | [Devices.Nes](../../../src/Emulation/WpfApp4.Emu.Devices.Nes/) | [testy](../../../tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests/) |
| Maszyna | [Machines.Nes](../../../src/Emulation/WpfApp4.Emu.Machines.Nes/) | [testy i ROM-y](../../../tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests/) |
| Moduł aplikacji | [Modules.Nes](../../../src/Modules/WpfApp4.Modules.Nes/) | [testy](../../../tests/Modules/WpfApp4.Modules.Nes.Tests/) |
