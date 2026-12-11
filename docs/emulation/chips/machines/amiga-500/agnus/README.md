# Agnus: Copper, Blitter i DMA

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../../checklist.md).

## Implementacja

- Układ i rejestry: [AmigaCustomChips.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCustomChips.cs).
- Copper: [AmigaCopper.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCopper.cs).
- Blitter: [AmigaBlitter.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaBlitter.cs).
- Testy: [AmigaCopperTests.cs](../../../../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaCopperTests.cs), [AmigaBlitterTests.cs](../../../../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaBlitterTests.cs), [AmigaSpriteDmaIntegrationTests.cs](../../../../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaSpriteDmaIntegrationTests.cs).
- Użycie: Amiga 500 OCS.
- Znane ograniczenia: arbitraż slotów DMA jest przybliżony, a ECS niezaimplementowane.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../../checklist.md) oraz [inwentarzu](../../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Powiązane materiały

[Indeks układów](../../../README.md), [checklista](../../../checklist.md).
