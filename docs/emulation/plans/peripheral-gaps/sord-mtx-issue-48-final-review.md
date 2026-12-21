# Odbiór końcowy #48

## Stan

Plan, aktualizacja 2026-12-21. Zakres obejmuje weryfikację emulacji i narzędzi z [#48](https://github.com/prachwal/wpfApp4/issues/48). Próby lokalne nie zastępują pomiarów sprzętowych.

## Wyniki

- Sord M5: 75 testów rdzenia i 3 modułu. MTX: 51 rdzenia i 9 modułu. Drukarki: 104. CoCo: 44. NEC: 9. Wszystkie przeszły.
- FD-5: MCP potwierdził odczyt i zapis z odtworzeniem w trakcie transferu dla 160 i 320 KiB. Oryginalny BASIC-F utworzył `CHANGE`, dopisał `SECOND`, zapisał obraz i odczytał rekord po odmontowaniu, resecie i ponownym zamontowaniu. Testy obejmują ochronę zapisu i błędne sektory. [Plan FD-5](sordm5-fd5-boot.md).
- SI-5: lokalny M5 Terminal przeszedł próbę pętli zwrotnej przez MCP. PI-5: testy trybów, handshake i wektorów trybu 2 przeszły. [SI-5](sordm5-si5-rom.md), [PI-5](sord-pi5-diagnostics.md).
- PT-5: MCP przechwycił 18 par `PRT:`/`PRI:` z kontrolowanymi znakami, długościami i CR/LF/FF. Bloki PRI z LIST i PRINT# mają po 8 kolumn. Porównanie MSB z C# objęło 18 strumieni i 3 próbki syntetyczne. [Podgląd PT-5](sord-pt5-preview.md).
- FDX: próby Type 03/07 i trwałości obrazu przeszły; READY korzysta z nominalnych zboczy INDEX. [Analiza czasu](mtx-fdx-ready-timing.md). HDX ma diagnostykę BIOS i syntetyczne wektory SASI. [Plan MTX](mtx-fdx-hdx.md).

## Narzędzia

Pełne odkrywanie `python -m unittest discover -s scripts -p 'test_*.py'` przeszło 45/45. Testy obejmują manifesty, generatory, błędne wejścia i sprzątanie MCP po awarii. Sprawdzono pomoc 18 wybranych poleceń CLI. Próba MCP PT-5 potwierdziła pełny cykl uruchomienia, przechwycenia i zamknięcia.

## Regresja Amstrad

Test rozruchu CP/M przeszedł na odizolowanym `da96325c`, lecz przy limicie 300 klatek nie przeszedł na bieżącym kodzie. Izolacja wskazała czasowane transfery PIO FDC. Próba z dłuższym limitem osiągnęła CP/M w klatce 307. Ślad nie wykazał overrun ani nieprawidłowego wyniku READ DATA. Limit testu zwiększono do 600; test przeszedł bez pominięć. Nie zmieniono emulacji CPC ani FDC.

[Komenda, log bazowy i pierwsza nieudana asercja](sord-mtx-issue-48-amstrad-baseline.json) oraz [pomiar klatki rozruchu](sord-mtx-issue-48-amstrad-frames.json).

## Ograniczenia

Brakuje potwierdzenia rozruchu oryginalnego systemu z dysku FD-5, ROM-u opcjonalnej płytki SI-5, pełnej netlisty PI-5, pomiaru mechanizmu i BUSY PT-5, analogowego czasu READY FDX oraz oryginalnego sterownika i geometrii HDX. Próby obrazów, podglądu i syntetycznych wektorów nie potwierdzają działania fizycznego sprzętu. Materiały firmware pozostają lokalne.

## Zmiany

[Handshaki Sord](https://github.com/prachwal/wpfApp4/commit/1ec79789), [READY FD-5](https://github.com/prachwal/wpfApp4/commit/d7cdd927), [przerwania PIO](https://github.com/prachwal/wpfApp4/commit/33dca04b), [czasowanie FDC](https://github.com/prachwal/wpfApp4/commit/eae27ba0), [obraz testowy](https://github.com/prachwal/wpfApp4/commit/660cb5c1), [manifesty](https://github.com/prachwal/wpfApp4/commit/977af106), [MFM](https://github.com/prachwal/wpfApp4/commit/d6a17338), [PT-5](https://github.com/prachwal/wpfApp4/commit/569ccca8), [FDX](https://github.com/prachwal/wpfApp4/commit/1240b688), [HDX](https://github.com/prachwal/wpfApp4/commit/6621e240), [SI-5](https://github.com/prachwal/wpfApp4/commit/ed679ad7), [PI-5](https://github.com/prachwal/wpfApp4/commit/47a6e8ca), [trwałość FD-5](https://github.com/prachwal/wpfApp4/commit/5781e5cb), [próby kontrolowane PT-5](https://github.com/prachwal/wpfApp4/commit/748ac86f).
