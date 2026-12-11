# Kontroler 8042

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../../checklist.md).

## Implementacja

- Kod: [Kbc8042.cs](../../../../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Kbc8042.cs).
- Użycie: PC/AT, klawiatura i port systemowy.
- Znane ograniczenie: Model interfejsu; bez emulacji firmware MCS-48.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../../checklist.md) oraz [inwentarzu](../../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Powiązane materiały

[Indeks układów](../../../README.md), [checklista](../../../checklist.md).
