# CreatiVision — drugi kanał audio

## Stan

Plan, aktualizacja 2026-12-20.

## Ustalenia

Obecny parser wybiera pierwszy kanał. Schemat interfejsu kasety wskazuje połączenia, lecz funkcja drugiego kanału pliku wymaga potwierdzenia na nagraniach.

Punkty wejścia w projekcie — CreatiVisionTape, odczyt PCM WAV.

## Zadania

Sprawdzić nagrania stereo i schemat CSM. Jeśli kanał audio jest potwierdzony, rozdzielić próbki danych i audio, zsynchronizować odtwarzanie z silnikiem i pozycją. Zachować obsługę mono.

## Weryfikacja

Test WAV z różnymi kanałami sprawdza poziom wejścia danych i próbki audio, pauzę silnika oraz przywrócenie pozycji.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://www.8bit-homecomputermuseum.at/repair/creativision_datasette_interface/Creativision_datasette_interface.html)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

