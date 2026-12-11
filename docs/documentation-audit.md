# Stan porządkowania dokumentacji

## Cel

Ten plik śledzi nierozwiązane braki strukturalne. Zasady nazewnictwa, rozmieszczania i utrzymania są w [standardzie dokumentacji](documentation-standard.md), a bieżące punkty wejścia w [indeksie](README.md).

## Ukończone porządki

- Plany i specyfikacje emulacji są rozdzielone do `docs/emulation/plans/` i `docs/emulation/specs/`.
- Dokumentacja emulacji ma własny [indeks](emulation/README.md); rejestry układów mają osobny [indeks](emulation/chips/README.md).
- Strony `chip-inventory.md` i `amiga-chip-status.md` są krótkimi odsyłaczami do dokumentów nadrzędnych; nowe treści należy dopisywać wyłącznie w inwentarzu i indeksie układów.
- Zaktualizowano odnośniki do przeniesionych projektów i planów.
- Dodano indeks wszystkich 93 wersjonowanych projektów `src/`; walidator dokumentacji sprawdza jego kompletność.
- Dodano wspólne indeksy projektów obsługi nośników i muzyki.

## Pozostałe braki

1. Dodać przewodnik uruchomienia aplikacji dla użytkownika.
2. Dodać przewodnik deweloperski, który zbiera procedury środowiska, build/test i weryfikację runtime, zamiast kopiować je z `AGENTS.md`.
3. Przejrzeć statusy planów i oznaczyć zakończone lub zastąpione dokumenty, potwierdzając stan względem kodu.
4. Przy redakcji dokumentów emulacji sprawdzać, czy szczegóły należą do dokumentu maszyny, karty układu, checklisty czy planu; zachować jeden dokument nadrzędny na dany temat.
