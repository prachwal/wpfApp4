# Odbiór peryferiów Sord M5 i MTX

## Stan

Plan, aktualizacja 2026-12-21. Zakres określa [zgłoszenie #48](https://github.com/prachwal/wpfApp4/issues/48), a stan urządzeń opisują [plany peryferiów](README.md).

## Materiały

[Spis materiałów](sord-mtx-materials.json) zawiera rozmiary, CRC32, SHA-1, SHA-256 i lokalizacje względne. Użytkownik potwierdził zgodę na lokalne testy. Licencje na redystrybucję pozostają niepotwierdzone. Pliki binarne nie są częścią repozytorium.

`python scripts/check-sord-mtx-materials.py` porównuje lokalne pliki i elementy archiwów ze spisem. Wszystkie 10 pozycji zgadzało się podczas sprawdzenia. `python scripts/rom-readiness.py` potwierdził obecność BIOS-u Sord, FD-5 i FDX. Opcjonalny ROM płytki SI-5 pozostaje nieobecny.

## Wyniki

- Końcowe testy docelowe przeszły. Sord M5: 75 testów rdzenia i 3 modułu. MTX: 51 rdzenia i 9 modułu. Drukarki: 104 testy, CoCo: 44, NEC: 9. Walidacja dokumentacji objęła 362 pliki, a testy generatora FD-5 przeszły 3/3. [Weryfikacja końcowa](sord-mtx-issue-48-final-review.md) obejmuje także test CP/M Amstrad.
- Sord M5: 75 testów rdzenia, w tym migawki FD-5, ochrona zapisu, błędny sektor, reset SI-5 i konflikty PI-5. Wyniki modułów i MTX podano poniżej.
- SI-5: lokalny kartridż M5 Terminal uruchomił się przez MCP. Klawisz Q wysłał `q`, znak `K` z wejścia szeregowego pojawił się na ekranie, a pętla zwrotna wysłała i wyświetliła `z`. Poprawiono priorytet CTC i potwierdzono go testem regresji. [Wektory UART](sord-si5-uart-diagnostics.md) obejmują 7E1 i 8N1; próba CoCo 6551 potwierdziła pętlę zwrotną. Zawartość opcjonalnego ROM-u płytki pozostaje niepotwierdzona.
- PI-5: testy PPI obejmują kierunki portów, STB, ACK, reset i odtworzenie stanu. MCP potwierdził wymianę bajtów i migawki na obu pojemnościach oraz ochronę zależności FD-5. [Diagnostyka PI-5](sord-pi5-diagnostics.md) obejmuje walidator netlisty i wektory trybu 2. Pełny schemat PI-5 pozostaje niepotwierdzony.
- PT-5: MCP potwierdził 18 par PRT/PRI z kontrolowanymi znakami, długościami i CR/LF/FF. LIST i PRINT# dały zgodne glify A/B. 255/256 znaków utworzyło 255/256 bloków po 8 kolumn. [Niezależny renderer](sord-pt5-preview.md) porównano pikselowo z C# dla 18 śladów i 3 próbek syntetycznych. Interpretacja ESC K przyjmuje konwencję Epson. Fizyczny mechanizm i przebieg BUSY wymagają pomiaru sprzętu.
- FD-5: próby MCP z diagnostycznym ROM-em przeszły dla 160 i 320 KiB, z odczytem i zapisem sektora, odtworzeniem w trakcie transferu i porównaniem całego obrazu. Po modelowaniu zmian READY oryginalny firmware przeszedł do SENSE INTERRUPT STATUS i RECALIBRATE. Testy BASIC-F przeszły dla obu pojemności, a MCP potwierdził SENSE INTERRUPT STATUS z pustym obrazem 160 KiB. Rozruch rzeczywistego systemu dyskowego pozostaje niezweryfikowany. Czas rozpędzania mechaniki nie został zmierzony.
- Ślad oryginalnego FD-5 wykazał 256 INI, TC i prawidłowy odczyt siedmiu bajtów wyniku READ DATA. Na nowym obrazie 160 KiB wygenerowanym przez `scripts/create-sord-fd5.py` MCP utworzył plik `CHANGE`, dopisał rekord, zapisał obraz, odmontował go, zresetował komputer i po ponownym zamontowaniu odczytał `SECOND`. Testy obejmują też migawki i błędy dla obu pojemności. Próba potwierdza tę ścieżkę pliku. Wcześniejszy błąd 107 dotyczył modelu z przedwczesnym IRQ, a próba OPEN na pustym obrazie pozostawała w oczekiwaniu. Rozruch oryginalnego systemu dyskowego i pełna zgodność katalogu pozostają niezweryfikowane. Szczegóły zawiera [plan FD-5](sordm5-fd5-boot.md), a dekodowanie MFM opisuje [diagnostyka FD-5](sord-fd5-mfm.md).
- MTX FDX: próby MCP objęły obrazy Type 03 i 07 oraz zapis i ponowne montowanie. Model przywraca RY5 po OUT 45h na następnym nominalnym zboczu INDEX. [Analizator FDX](mtx-fdx-ready-timing.md) porównuje model z C#; dokładne czasowanie analogowe pozostaje niezweryfikowane. [Diagnostyka HDX](mtx-hdx-diagnostics.md) obejmuje BIOS i syntetyczne SASI. Brakuje sterownika potwierdzającego geometrię i odczyt/zapis. Wyniki opisuje [plan FDX](mtx-fdx-hdx.md).
- Pomiary Release, najlepszy z siedmiu przebiegów, wykazały 74,71 → 74,50 ms dla 90 klatek odczytu portu 50h bez rozszerzeń, 0 B. Dla 5 mln odczytów PPI IBM 5150 w trybie 0 uzyskano 44,46 → 34,52 ms, 0 B. Próba SI-5, najlepszy z pięciu przebiegów miliona transferów, dała 214,3 → 213,1 ms i 24 → 24 B.
- Wspólny FDC, Release bez kompilacji warstwowej, 5 mln par Advance/IRQ w stanie bezczynności, najlepszy z siedmiu przebiegów, 50,50 → 53,39 ms i 0 B. Powtórzenie dało 50,71 → 53,68 ms. Zmiana zachowuje wymagane przerwania PIO i opóźnienie ruchu głowicy kosztem około 6% w tym mikropomiarze.
- Po zmianie gotowości bajtów ten sam pomiar wyniósł 53,30 → 53,72 ms, 0 B. Powtórzenia po zmianie dały 53,76 i 53,89 ms. Pomiar dotyczy bezczynnego FDC.
