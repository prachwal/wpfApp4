# Odbiór peryferiów Sord M5 i MTX

## Stan

Plan, aktualizacja 2026-12-21. Zakres określa [zgłoszenie #48](https://github.com/prachwal/wpfApp4/issues/48), a stan urządzeń opisują [plany peryferiów](README.md).

## Materiały

[Spis materiałów](sord-mtx-materials.json) zawiera rozmiary, CRC32, SHA-1, SHA-256 i lokalizacje względne. Użytkownik potwierdził zgodę na lokalne testy. Licencje na redystrybucję pozostają niepotwierdzone. Pliki binarne nie są częścią repozytorium.

`python scripts/check-sord-mtx-materials.py` porównuje lokalne pliki i elementy archiwów ze spisem. Wszystkie 10 pozycji zgadzało się podczas sprawdzenia. `python scripts/rom-readiness.py` potwierdził obecność BIOS-u Sord, FD-5 i FDX. Opcjonalny ROM płytki SI-5 pozostaje nieobecny.

## Wyniki

- Sord M5: 63 testy rdzenia i 3 testy modułu. MTX: 50 testów rdzenia i 9 testów modułu. Testy współdzielonego PPI oraz kompilacja Release zakończyły się powodzeniem. Kompilacja modułu Sord i aplikacji miała 0 ostrzeżeń i 0 błędów.
- SI-5: lokalny kartridż M5 Terminal uruchomił się przez MCP. Klawisz Q wysłał `q`, znak `K` z wejścia szeregowego pojawił się na ekranie, a pętla zwrotna wysłała i wyświetliła `z`. Poprawiono priorytet CTC i potwierdzono go testem regresji. Zawartość opcjonalnego ROM-u płytki pozostaje niepotwierdzona.
- PI-5: testy PPI obejmują kierunki portów, STB, ACK i odtworzenie stanu. MCP potwierdził wymianę bajtów oraz odtworzenie stanu na obu pojemnościach. Pełny schemat PI-5 pozostaje niepotwierdzony.
- PT-5: BASIC-F przez MCP wysłał 12 bajtów `PRT:` i 122 bajty `PRI:` do odbiornika Centronics. Fizyczny mechanizm, raster i przebieg BUSY wymagają pomiaru sprzętu.
- FD-5: próby MCP z diagnostycznym ROM-em przeszły dla 160 i 320 KiB, z odczytem i zapisem sektora, odtworzeniem w trakcie transferu i porównaniem całego obrazu. Po modelowaniu zmian READY oryginalny firmware przeszedł do SENSE INTERRUPT STATUS i RECALIBRATE. Testy BASIC-F przeszły dla obu pojemności, a MCP potwierdził SENSE INTERRUPT STATUS z pustym obrazem 160 KiB. Rozruch rzeczywistego systemu dyskowego pozostaje niezweryfikowany. Czas rozpędzania mechaniki nie został zmierzony.
- Po poprawce gotowości bajtu ślad oryginalnego FD-5 wykazał 256 INI, TC i prawidłowy odczyt siedmiu bajtów wyniku READ DATA. MCP potwierdził Ready bez nośnika i wpisanie `OPEN "FX:TEST" FOR OUTPUT AS#1` po włożeniu pustego obrazu. OPEN pozostaje w oczekiwaniu na PI-5. Wcześniejsze `Err 107` dotyczyło starszego modelu z przedwczesnym IRQ. Obraz generacyjny MAME nie był dostępny lokalnie, a przeglądarka zablokowała pobranie z witryny autora rekonstrukcji. Rozruch i obsługa plików na sformatowanym nośniku pozostają otwarte. Szczegóły zawiera [plan FD-5](sordm5-fd5-boot.md).
- MTX FDX: próby MCP objęły obrazy Type 03 i 07 oraz zapis i ponowne montowanie. Wyniki i ograniczenia opisuje [plan FDX](mtx-fdx-hdx.md).
- Pomiary Release, najlepszy z siedmiu przebiegów, wykazały 74,71 → 74,50 ms dla 90 klatek odczytu portu 50h bez rozszerzeń, 0 B. Dla 5 mln odczytów PPI IBM 5150 w trybie 0 uzyskano 44,46 → 34,52 ms, 0 B. Próba SI-5, najlepszy z pięciu przebiegów miliona transferów, dała 214,3 → 213,1 ms i 24 → 24 B.
- Wspólny FDC, Release bez kompilacji warstwowej, 5 mln par Advance/IRQ w stanie bezczynności, najlepszy z siedmiu przebiegów, 50,50 → 53,39 ms i 0 B. Powtórzenie dało 50,71 → 53,68 ms. Zmiana zachowuje wymagane przerwania PIO i opóźnienie ruchu głowicy kosztem około 6% w tym mikropomiarze.
- Po zmianie gotowości bajtów ten sam pomiar wyniósł 53,30 → 53,72 ms, 0 B. Powtórzenia po zmianie dały 53,76 i 53,89 ms. Pomiar dotyczy bezczynnego FDC.
