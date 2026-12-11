# Paula UART

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../checklist.md).

## Implementacja

- Kod: [AmigaPaulaSerial.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaPaulaSerial.cs).
- Użycie: Amiga 500, Chip demos.
- Znane ograniczenie: Wspólny kabel bajtowy nie przenosi bitu dziewiątego.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../checklist.md) oraz [inwentarzu](../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Powiązane materiały

[Indeks układów](../../README.md), [checklista](../../checklist.md).
