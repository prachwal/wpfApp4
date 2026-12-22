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
zgodności pełnego śladu. To wcześniejszy pomiar wybranego zbioru. Wtedy pracy
wymagały granice instrukcji z pustą kolejką, część śladów skoków i flagi przy DIV/IDIV.
Pełna zgodność T-20 pozostaje otwarta.

Obsługa wyjątków DIV/IDIV odtwarza flagi zapisane przez CORD i POSTIDIV.
Wczesny błąd używa wyniku odjęcia dzielnika od górnej połowy po
normalizacji znaku, a późny błąd IDIV uwzględnia ostatnie odejmowanie próbne
i końcowy obrót CF. AAM z podstawą zero zapisuje flagi odejmowania 0−0.
Źródłem modelu jest analiza [mikrokodu dzielenia](https://www.righto.com/2023/04/reverse-engineering-8086-divide-microcode.html)
oraz ślady sprzętowe SST. Testy regresji sprawdzają flagi na stosie dla obu
szerokości i obu ścieżek wyjątku IDIV.

Po poprawce pełne 120 000 wektorów z tych 13 plików osiągnęło 100,0%
zgodności funkcjonalnej według masek SST i porównania RAM. Zgodność liczby
taktów wyniosła 30,9% (pełna kolejka 53,6%, pusta 8,3%), kształtu śladu 21,4%,
a pełnego śladu 21,3%. Dla krótkiego JMP pełny ślad nie pasował w żadnym
z 10 000 przypadków. Harmonogram pobrań po skoku i stan magistrali na początku
instrukcji przy pustej kolejce pozostają do zbadania. Wynik nie obejmuje
pozostałych instrukcji ani pełnego pomiaru sprzętowego 8086.

Pomiar Release ADD/JMP, 250 000 kroków, najlepszy z pięciu po rozgrzaniu:
tryb szybki 40,32 → 39,30 ms, dokładny 90,48 → 91,00 ms, 0 B alokacji
w obu trybach. Wyniki zależą od obciążenia hosta.

W trybie dokładnym 8088 krótki JMP kończy rozpoczęte pobranie sekwencyjne,
opróżnia kolejkę i rozpoczyna pobranie celu. Uprząż SST dla pustej kolejki
odtwarza pierwszy kod w dekoderze i pobranie następnego bajtu od T2.
Uwzględniono również zegar ładowania następnego kodu po T4. Model nie przenosi
jeszcze harmonogramu EB na pozostałe skoki ani na 8086.

Na tym samym zbiorze 120 000 wektorów zgodność funkcjonalna pozostała 100,0%,
liczba taktów wzrosła z 30,9% do 49,1%, a pełny ślad z 21,3% do 39,2%.
EB i NOP osiągnęły 10 000/10 000 zgodnych taktów i pełnych śladów każdy.
Pozostałe instrukcje nadal mają rozbieżności czasowe. Pomiar ADD/JMP Release,
250 000 kroków, najlepszy z pięciu po rozgrzaniu, dał 39,29 → 39,50 ms
w trybie szybkim i 89,91 → 91,00 ms w dokładnym, 0 B w obu. Pierwsza próba
po zmianie trybu dokładnego dała 92,83 ms, stąd powtórzenie.

Źródła i uruchomienie testu `SingleStep8088Tests` opisują
[SingleStepTests 8088 v2](https://github.com/SingleStepTests/8088) i
[analiza prefetch MartyPC](https://martypc.blogspot.com/2023/08/the-8088-prefetch-algorithm.html).
Zestaw SST należy umieścić lokalnie i wskazać przez `WPFAPP_SST8088`.
Tabele czasów Intela nie stanowią kryterium zgodności śladu SST.

## Powiązane materiały

[Indeks układów](../../README.md), [checklista](../../checklist.md).
