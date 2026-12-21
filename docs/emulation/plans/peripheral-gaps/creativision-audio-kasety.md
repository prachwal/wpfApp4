# CreatiVision — drugi kanał audio

## Stan

Odtwarzanie drugiego kanału stereo jest podłączone do miksera. Pozycja i silnik są wspólne z odczytem danych. Pliki mono zachowują dotychczasowe działanie.

## Ustalenia

Opis interfejsu wskazuje muzykę z drugiej ścieżki komercyjnych kaset. Relacja użytkownika sprzętu potwierdza jednoczesne odczytywanie danych i odsłuch muzyki. Przyjęto lewy kanał WAV dla danych i prawy dla muzyki. Kolejność kanałów zależy od sposobu digitalizacji i wymaga sprawdzenia na oryginalnym nagraniu.

Punkty wejścia w projekcie — CreatiVisionTape, odczyt PCM WAV.

## Zadania

Rozdzielono próbki danych i audio. Odsłuch korzysta z pozycji taśmy i zatrzymuje się wraz z silnikiem.

## Weryfikacja

Test WAV z różnymi kanałami sprawdza poziom wejścia danych i próbki audio, pauzę silnika oraz przywrócenie pozycji. Odsłuch oryginalnego nagrania pozostaje do sprawdzenia.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://www.8bit-homecomputermuseum.at/repair/creativision_datasette_interface/Creativision_datasette_interface.html)
- [Relacja o odsłuchu drugiego kanału](https://www.madrigaldesign.it/forum/viewtopic.php?f=10&t=424&start=10)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

