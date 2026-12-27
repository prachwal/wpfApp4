# Amiga 500: stan implementacji układów

## Cel i zakres

Ile z każdego układu Amigi 500 (PAL OCS) działa w emulatorze i czego brakuje. Opis zachowania jest w [amiga.md](../../amiga.md).

## Stan

obowiązuje. Aktualizacja: 2026-12-27.

## Układy

| Układ | Ile | Działa | Brakuje |
|---|---|---|---|
| **68000** (procesor) | **100%** kolejki prefetch | instrukcje, flagi, dwusłowowa kolejka prefetch `IRC`/`IRD`, opóźnienie wyjątku `Trace`, `STOP`, wait-states Chip RAM przy zajętym DMA Agnusa | drobne różnice mikrocykli poza Chip RAM |
| **CIA 8520** ×2 | **100%** funkcji | porty, timery z wyjściami PB6/PB7, przerwania, TOD, port szeregowy, ogień joysticka na PA6/PA7, wejście FLAG (impuls indeksu stacji), pełny zapis stanu | potok timera jest modelem 6526A sprawdzonym programami Lorenza na C64 (17 z 17), nie zmierzonym na 8520; wyjście /PC nie jest wyprowadzone |
| **Gary + A501 RTC** | **100%** dekodowania A500 | RAM z odbiciami, ROM i jego nakładka po starcie, CIA w całym bloku, układy specjalne pod `$C00000`, zegar RTC OKI MSM6242B (`$DC0000`–`$DCFFFF`) w `a500-pal-1m`, `RESET`, reset z klawiatury | nic w tym układzie; logika napędów jest w rdzeniu stacji, zob. wiersz Paula |
| **Kontroler klawiatury** | **100%** protokołu A500 | kody klawiszy, potwierdzanie, Caps Lock, sekwencja startowa, odzyskiwanie synchronizacji, przepełnienie bufora, Ctrl+Amiga+Amiga | bufor ma 256 kodów zamiast 10, żeby mieściło się wklejanie tekstu |
| **Agnus** (DMA, Copper, Blitter) | pełny arbiter OCS | pełna oś 227 slotów DMA na linię (`AmigaDmaScheduler`: Refresh → Disk → Audio → Sprites → Bitplanes → Copper → Blitter/CPU z `BLTPRI`); Copper mid-scanline; krokowy Blitter słowo-po-słowie/piksel-po-pikselu; przeplot PAL 312/313 (`LOF` / `VPOSW`); `POT0DAT`/`POT1DAT` + `POTGO` | brak zestawu ECS |
| **Paula** (dźwięk, dysk, UART) | pełny rdzeń OCS | maszyna stanów DMA audio (`000`–`101`) w 4 slotach linii, stereo PCM, filtr LED PA1 + filtr RC 4,42 kHz; UART 8/9-bit (`SERDAT`/`SERDATR`, parzystość/framing, TBE/RBF, overflow, UARTBRK); stacje DF0/DF1: `.adf` (901 120 B), rozszerzone `.adf` (`UAE--ADF`/`UAE-1ADF` o zmiennej długości ścieżki MFM), `.dms` (tryby 0–4) i słabe bity (`SetTrackWeakBits`) | wspólny kabel szeregowy przenosi 8-bitowe bajty; brak trybów DMS Heavy1/Heavy2 (5/6) oraz `.ipf`/`.scp` |
| **Denise** (obraz) | pełny OCS | paleta RGB12, segmentowy rendering mid-scanline przy zapisach Coppera, LoRes i HiRes, okna (`DIWSTRT`/`DIWSTOP`, `DDFSTRT`/`DDFSTOP`, VBLANK 0–24), przewijanie (`BPLCON1`), dual playfield z `PF2PRI`, HAM, EHB, przeplot 312/313 (`LACE`/`LOF`), obraz 640×512; 8 sprite'ów LoRes z priorytetami, parami dołączonymi i kolizjami `CLXCON`/`CLXDAT` | ECS; sprite'y i kolizje obliczane na granicach segmentów Coppera |

Autokonfiguracja rozszerzeń nie należy do Gary'ego: robią ją same karty, a pusta szyna odpowiada poprawnie (DiagROM widzi 0 kart).

Stacje DF0 i DF1 działają w module: wkładanie, wyjmowanie i zapis plików `.adf` oraz odczyt `.dms` i rozszerzonych `.adf` (`UAE--ADF` / `UAE-1ADF`), także przez MCP, z ochroną przed zapisem i wykrywaniem konfliktów zewnętrznych. Joysticki cyfrowe na portach 1 i 2 korzystają z `JOY0DAT`/`JOY1DAT` i MCP; profil `a500-pal-1m` zawiera zegar czasu rzeczywistego A501 (`AmigaRtc`).

## Skąd te liczby

- **68000:** dwusłowowa kolejka prefetch `IRC`/`IRD`, opóźnienie `Trace`, obsługa `STOP` i wait-states Chip RAM przy zajętym DMA (`SingleStep68000Tests`, `AmigaMachineTests`).
- **CIA, Gary, A501 RTC, klawiatura:** funkcje z powyższej listy pokryte testami `AmigaCiaAndBusTests` (w tym odczyt/zapis BCD RTC pod `$DC0000` oraz `POT0DAT`/`POT1DAT`) i `AmigaInputTests`. DiagROM 2.0 przechodzi sześć testów CIA, dekoduje klawisze i wykrywa pamięć w obu profilach.
- **Agnus i Blitter:** pokryte testami `AmigaBlitterTests`, `AmigaCopperTests` oraz `AmigaAgnusDemoTests` (arbitraż 227 slotów, krokowe wykonywanie Blittera, contention z `BLTPRI=0/1`, mid-scanline Copper/Denise i `WAIT` z `BFD=0`).
- **Paula audio i UART:** pokryte testami `AmigaPaulaAudioDmaTests` (maszyna stanów `000`–`101`, 2-slotowe przeładowanie `AUDxLC`/`AUDxLEN`, IRQ), `AmigaPaulaAudioTests` i `AmigaPaulaSerialTests` (9-bitowe ramki, parzystość, `UARTBRK`).
- **Stacja dyskietek:** pokryta testami `AmigaFloppyTests`, `AmigaFloppyRawMfmTests` (kodowanie/dekodowanie MFM, trackdisk DMA, zapis z powrotem, `UAE--ADF` / `UAE-1ADF` ze zmienną długością ścieżki i niestandardowym `DSKSYNC`, słabe bity, dekoder `.dms` tryby 0–4, `0 B` alokacji w `ScanlineTick`) oraz `AmigaModuleTests` (montowanie `.adf`/`.dms`/extended `.adf`, zapis, konflikty `.conflict-*`, stany F5/F9).
- **Denise:** pokryta testami `AmigaDeniseTests`, `AmigaDenisePlayfieldTests`, `AmigaSpriteTests`, `AmigaSpriteDmaIntegrationTests` i `AmigaMachineTests` (przeplot LOF 312/313, mid-scanline `COLORxx`/`BPLCON0`/`BPL1MOD`/sprite reuse). Pomiar w `AmigaPerformanceTests` (Release, najlepszy z pięciu): `0 B` alokacji w gorących pętlach CPU, DMA, Blittera, stacji dyskietek i renderowania Denise (z podziałami mid-line i bez nich).

## Następne kroki

Workbench 1.3 bootuje z pliku ADF w działającej aplikacji (sprawdzone ręcznie, z lokalnym `kick13.rom`). Ewentualne rozszerzenie dekodera dyskietek w przyszłości to tryby DMS Heavy1/Heavy2 (5/6) oraz kontenery flux `.ipf`/`.scp`.
