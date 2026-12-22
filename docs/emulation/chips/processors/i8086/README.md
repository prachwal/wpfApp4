# Intel 8086

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../checklist.md).

## Implementacja

- Kod: [Cpu8086.cs](../../../../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Cpu8086.cs).
- Użycie: PC/XT.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../checklist.md) oraz [inwentarzu](../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Kolejka i magistrala 8088/8086

Tryb dokładny modeluje kolejkę 4 B w 8088 i 6 B w 8086, transfery T1–T4,
arbitraż dostępu EU i opróżnianie po skoku. Dla operacji ALU z celem w pamięci
uwzględnia czas wykonania między odczytem a zapisem oraz końcowy T4 zapisu.
Przesunięcie SHL z CL aktualizuje OF według ostatniego przesunięcia, zgodnie
z obserwacją wektorów 8088. Tryb szybki zachowuje rozliczanie instrukcji.

Porównanie SST v2 na pierwszych 1000 wektorach z każdego z 13 plików
`00,01,89,8B,90,EB,D2.4,D3.4,D4,F6.6,F6.7,F7.6,F7.7` dało 73,4% → 80,7%
zgodności funkcjonalnej, 27,3% → 31,1% zgodności liczby taktów i 15,5% → 20,7%
zgodności pełnego śladu. To pomiar wybranego zbioru. Nadal wymagają pracy
granice instrukcji z pustą kolejką, część śladów skoków i flagi przy DIV/IDIV.
Pełna zgodność T-20 pozostaje otwarta.

Źródła i uruchomienie testu `SingleStep8088Tests` opisują
[SingleStepTests 8088 v2](https://github.com/SingleStepTests/8088) i
[analiza prefetch MartyPC](https://martypc.blogspot.com/2023/08/the-8088-prefetch-algorithm.html).
Zestaw SST należy umieścić lokalnie i wskazać przez `WPFAPP_SST8088`.
Tabele czasów Intela nie stanowią kryterium zgodności śladu SST.

## Powiązane materiały

[Indeks układów](../../README.md), [checklista](../../checklist.md).
