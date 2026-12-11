# Protokół klawiatury Amiga

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟢 Protokół klawiatury opisany i objęty testami. Emulator rozszerza bufor zdarzeń względem sprzętu; [checklista](../../../checklist.md).

## Implementacja i dowody

- HLE protokołu: [AmigaKeyboard.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaKeyboard.cs).
- Testy wejścia: [AmigaInputTests.cs](../../../../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaInputTests.cs).
- Ograniczenia: [audyt układów Amigi](../../README.md).

## Implementacja

- Kod: [AmigaKeyboard.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaKeyboard.cs).
- Użycie: Amiga 500.
- Znane ograniczenie: Bufor klawiszy emulatora jest większy niż sprzętowy.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../../checklist.md) oraz [inwentarzu](../../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Powiązane materiały

[Indeks układów](../../../README.md), [checklista](../../../checklist.md).
