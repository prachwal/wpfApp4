# Etap 4: Brakujące układy PC / sieć i przebudowa dem PC

## Cel i zakres

Dodanie dem i testerów dla brakujących układów rodziny IBM PC (`Wd1003Controller`, `XtIdeController`, `Ne2000`, `AtDmaController`, `CascadedPic8259`) oraz przebudowa istniejących dem PC w celu pełniejszego pokrycia funkcji sprzętowych.

## Stan

plan. Aktualizacja: 2026-12-10.

## Zadania: brakujące układy PC i sieć

- [x] **C4.1 Utworzyć `IdeControllerDemo.cs` (`Id = "pc.ide"`, `Chip = "WD1003 / XT-IDE"`, `Group = "IBM PC"`):**
  - Scenariusze dla `Wd1003Controller` (AT 16-bit) oraz `XtIdeController` (XT 8-bit) na małym obrazie dysku w pamięci.
  - Pokrycie komend: `IDENTIFY DRIVE`, `READ SECTORS`, `WRITE SECTORS`, rejestr błędów/statusu (`BSY`, `DRDY`, `DRQ`, `ERR`) i zgłaszanie IRQ.
  - `RunChecks`: odczyt geometrii `IDENTIFY`, zapis i ponowny odczyt sektora, obsługa błędu `ABRT` / `IDNF` dla nieprawidłowego LBA/CHS.
- [x] **C4.2 Utworzyć `Ne2000Demo.cs` (`Id = "pc.ne2000"`, `Chip = "NE2000 (DP8390)"`, `Group = "IBM PC"`):**
  - `DemoCapabilities.Registers | Events` z wewnętrznym backendem w pamięci (`net-hub` / pętla zwrotna bez dotykania sieci hosta).
  - Pokrycie stron rejestrów `CR` (`PS0..PS1`, `PAGE0..PAGE2`), inicjalizacji pierścienia RX (`PSTART`/`PSTOP`/`CURR`/`BNRY`), wysyłania ramki Ethernet (`TPSR`/`TBCR0..1`) i filtrowania po adresie MAC (`PAR0..5`) / broadcast.
  - `RunChecks`: przełączanie stron rejestrów, wysłanie i odbiór ramki w pętli zwrotnej, odrzucenie obcego adresu unicast oraz przerwania `PRX`/`PTX` w `ISR`.
- [x] **C4.3 Utworzyć `AtCascadeDemo.cs` (`Id = "pc.at_cascade"`, `Chip = "AT 8237 + 8259"`, `Group = "IBM PC"`):**
  - Rozszerzenie pokrycia `AtDmaController` (kanały 16-bitowe 5–7 z rejestrami stron) i `CascadedPic8259` (przerwania slave IRQ 8–15 kaskadowane przez master IRQ 2, podwójne `EOI`).
  - Zrealizowane przez rozszerzenie istniejących dem zamiast nowego pliku: `Dma16BitDemo` (kanały 5–7, strony 8Bh/89h/8Ah, bit 0 strony pominięty) i `PicCascadeDemo` (maska IRQ2 mastera; IRQ8/IRQ14 i podwójne EOI były już pokryte na prawdziwym 8088).

## Zadania: przebudowa istniejących dem PC

- [x] **C4.4 Rozbudowa `SoundBlasterDemo.cs`:**
  - Dodanie trybu odtwarzania próbek 8-bitowych przez DMA (`0x14`), komend miksera (`0x22`, `0x04` głośność głosu/master) oraz wersji DSP (`0xE1`) i automatycznego testu przerwania IRQ po zakończeniu bloku DMA.
  - Stan: DMA 14h/1Ch, wersja DSP (E1h) i IRQ po bloku były już w demo; doszły skrajne TC i sprawdzenie braku miksera. Mikser (indeks/dane 224h/225h, rejestry 04h/22h) należy do SB Pro (DSP 3.xx), a układ w repo to SB 2.0 (DSP 2.01), więc go nie dodano — wymagałby osobnej pracy nad układem.
- [x] **C4.5 Rozbudowa `AdLibOpl2Demo.cs`:**
  - Scenariusze: synteza FM 2-operatorowa (modulacja vs addycja, sprzężenie zwrotne `FB`), tryb perkusyjny (`Rhythm Mode`: Bass Drum, Snare, Tom, Cymbal, Hi-Hat) oraz timery OPL2 `T1`/`T2` ze statusem przepełnienia.
  - Stan: FM/addytywny, `FB`, timery i hi-hat były w demo; doszły BD, SD, TOM i talerz (każdy brzmi tylko z własnym bitem BDh).
- [x] **C4.6 Rozbudowa `Crtc6545Demo.cs`:**
  - Parametry: pozycja i miganie kursora (`R10..R11`, `R14..R15`), adres startowy (`R12..R13` — sprzętowe przewijanie), wysokość znaku (`R9`) i rejestry światła pióra (`R16..R17`).
  - Stan: kursor, miganie i adres startu były w demo; doszły scenariusze wysokości znaku (R9), migania 1/16 i 1/32 pola oraz pióra świetlnego (R16/R17, bit 6 statusu) wraz z parametrami `charHeight` i `strobe`.
- [x] **C4.7 Rozbudowa `Fdc765Demo.cs`:**
  - Scenariusze `Read Data` przez DMA, `Format Track` oraz `Recalibrate` + `Sense Interrupt Status` (`ST0..ST3`), tak aby pokryć pełny cykl pracy FDC.
  - Stan: Read Data przez DMA, Recalibrate i Sense Interrupt były w demo; doszedł scenariusz Format Track (4Dh, tabela CHRN przez kanał 2, wypełnienie F6h, TC i IRQ6, NW na zabezpieczonej dyskietce).
- [x] **C4.8 Rozbudowa `Uart8250Demo.cs` i `Pit8253ModesDemo.cs`:**
  - `Uart8250`: tryb FIFO 16550 (`FCR`), przerwania `IIR` (priorytety `RLS > RDA > THRE > MS`), sterowanie liniami `MCR`/`MSR` (`DTR/DSR`, `RTS/CTS`, `LOOP`).
  - `Pit8253`: weryfikacja wszystkich 6 trybów (0–5) na przebiegu wyjściowym, zatrzaskiwanie licznika (`Latch`) oraz odczyt bajtów LSB/MSB.
  - Stan: `Pit8253ModesDemo` już obejmuje tryby 0–5 na przebiegu OUT, zatrzask licznika, dostęp lo/hi i BCD — bez zmian. `Uart8250Demo` miał MCR/MSR, pętlę i priorytety RDA > THRE > modem; doszedł scenariusz błędu linii (OE, IIR = 06 przed RDA). Tryb FIFO 16550 (`FCR`) nie jest zrealizowany: `Uart8250` modeluje 8250 bez FIFO (ponytail w układzie), więc wymaga osobnej pracy nad układem, nie demem.

## Weryfikacja etapu

- [x] **C4.9 Dodać testy jednostkowe w `WpfApp4.Emu.ChipDemos.Tests`, uruchomić pełny zestaw testów `ChipDemos` i zaktualizować [chip-inventory.md](../../chips/inventory.md).**

## Powiązane materiały

- [Spis treści planu](README.md)
- [Spis układów](../../chips/inventory.md)
- [NE2000 — dokumentacja](../../ne2000.md)
