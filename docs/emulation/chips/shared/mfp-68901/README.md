# MFP 68901

## Cel i zakres

Wspólny model wielofunkcyjnego peryferium używanego przez Atari ST i Sharp X68000.

## Stan

🟠 Implementacja istnieje; podłączenie i kompletność przerwań zależą od maszyny.

## Implementacja i dowody

- Kod: [Mfp68901.cs](../../../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Mfp68901.cs).
- Atari ST: [atari-st.md](../../../atari-st.md); X68000: [x68000.md](../../../x68000.md).
- Przykładowe testy: [Mfp68901DemoTests.cs](../../../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Mfp68901DemoTests.cs); X68000 posiada testy integracji magistrali.

## Ograniczenia

Obecność wspólnego modelu nie potwierdza pełnego timingu MFP ani kompletności obu maszyn. Szczegóły pinów i przerwań sprawdź w dokumentach maszynowych.

## Powiązane materiały

[Inwentarz](../../inventory.md), [checklista](../../checklist.md).
