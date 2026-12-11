# Układy Atari

## Cel i zakres

Indeks układów Atari 800 i Atari ST. Zbiera implementacje, testy i ograniczenia bez utożsamiania działającego układu z kompletną maszyną.

## Atari 800

- ANTIC: [AtariAntic.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariAntic.cs), demo [AtariAnticDemo.cs](../../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariAnticDemo.cs).
- GTIA: [AtariGtia.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariGtia.cs), demo [AtariChipDemo.cs](../../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariChipDemo.cs).
- POKEY: [wspólny indeks](../../inventory.md#układy-wspólne-jedna-implementacja).

## Atari ST

- Shifter, MFP 68901, MC6850 ACIA i DMA/FDC: implementacje wymieniono w [inwentarzu](../../inventory.md#układy-jednej-maszyny); szerszy opis znajduje się w [atari-st.md](../../../atari-st.md).
- Główne ograniczenia: timing maszyny nie jest cycle-exact; MIDI i część funkcji wejścia pozostają niepełne.

## Stan i źródła

🟠 Oba systemy mają implementacje i testy/demo, lecz karta nie deklaruje pełnej zgodności sprzętowej. Wybrane konkretne źródła porównawcze należy dodać przy audycie każdej rodziny układów; nie używamy ogólnego linku do repozytorium jako dowodu.

## Powiązane materiały

[Atari ST](../../../atari-st.md), [inwentarz](../../inventory.md), [checklista](../../checklist.md).
