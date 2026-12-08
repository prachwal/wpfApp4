# Mega Drive i konsola 68000 (opcjonalne)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opisy: [megadrive.md](../../megadrive.md),
[console68000.md](../../console68000.md).

## G1. Wierniejszy YM2612

`Ym2612.cs` jest przybliżeniem. **[ZE ŹRÓDŁA]** algorytmy operatorów, obwiednie, detune, LFO, flaga busy, DAC.

- [ ] Testy: każdy z 8 algorytmów, czas ataku i wybrzmiewania, busy po zapisie. Pomiar kosztu na klatkę przed i po.

## G2. Czas VDP i Z80

FIFO, budżet slotów DMA, zatrzymanie 68000 podczas DMA, impuls przerwania Z80. **Wymaga zgody użytkownika** (gorąca
pętla, ryzyko regresji).

## G3. Mapery i SRAM

Zapis SRAM kartridża do pliku `.srm` obok ROM-u (z ochroną `MediaFileVersion`) i najpopularniejszy maper SSF2.

- [ ] Testy: SRAM przeżywa wyłączenie; ROM większy niż 4 MiB przełącza banki.

## C1. Przerwanie wejścia w konsoli 68000

Rejestr `$FF0006` przechowuje maskę, ale wejście nie zgłasza przerwania poziomu 1.

- [ ] Test: znak w buforze przy ustawionej masce daje poziom 1; odczyt znaku go opuszcza. Mały, dobry na rozruch Luny.
