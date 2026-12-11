# XT-IDE rev. 2

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../../checklist.md).

## Implementacja

- Kod: [XtIdeController.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Pc/XtIdeController.cs).
- Użycie: PC/XT.
- Znane ograniczenie: Polling; bez IRQ/DMA.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../../checklist.md) oraz [inwentarzu](../../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Powiązane materiały

[Indeks układów](../../../README.md), [checklista](../../../checklist.md).
