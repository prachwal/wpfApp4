# Einstein 256 — wejście audio kasety

## Stan

Odtwarzanie PCM WAV działa w profilu 256K. Dane wejściowe trafiają na bit 7 portu B AY, a próbki do miksera. Pozycja i dane są zapisywane w stanie. TC-01 pozostaje bez magnetofonu.

## Ustalenia

[Opis Einstein 256](https://www.tatungeinstein.co.uk/front/256.htm) wymienia wejście audio kasety tylko do odczytu. Nie ustalono, czy jest ono dostępne dla CPU jako dane. TC-01 ma inną konfigurację napędów.

## Zadania

- [x] Sprawdzić opis sprzętu i sterownik MAME. MAME udostępnia bit 7 wejścia kasety w profilu 256K.
- [x] Podłączyć PCM do miksera w profilu 256K. Opis sprzętu potwierdza port audio, a MAME nie określa jawnej trasy do głośnika.
- [x] Udostępnić wybór pliku i odtwarzanie przez moduł i MCP. Zachować stan odtwarzania.

## Odbiór

- [x] Testy magistrali sprawdzają próbki, zatrzymanie, zapis stanu i brak kasety w TC-01.
- [x] Test wejścia CPU sprawdza bit 7 zgodnie z mapą MAME.

## Źródła

- [Opis Einstein 256](https://www.tatungeinstein.co.uk/front/256.htm)
- [Sterownik Einstein w MAME](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
