# Gary i dekodowanie magistrali

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟢 Dekodowanie adresów A500 opisane w dokumentacji i pokryte testami. Ograniczenia: [checklista układów](../../../checklist.md).

## Implementacja i dowody

- Dekodowanie magistrali: [AmigaBus.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaBus.cs).
- Testy magistrali i mapy adresowej: [AmigaCiaAndBusTests.cs](../../../../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaCiaAndBusTests.cs).
- Szczegóły zakresu: [audyt układów Amigi](../../README.md).

## Implementacja

- Kod: [AmigaBus.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaBus.cs).
- Użycie: Amiga 500.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../../checklist.md) oraz [inwentarzu](../../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Powiązane materiały

[Indeks układów](../../../README.md), [checklista](../../../checklist.md).
