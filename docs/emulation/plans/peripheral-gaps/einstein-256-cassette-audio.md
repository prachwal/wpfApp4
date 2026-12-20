# Einstein 256 — wejście audio kasety

## Stan

Plan, aktualizacja 2026-12-20.

## Ustalenia

[Opis Einstein 256](https://www.tatungeinstein.co.uk/front/256.htm) wymienia wejście audio kasety tylko do odczytu. Nie ustalono, czy jest ono dostępne dla CPU jako dane. TC-01 ma inną konfigurację napędów.

## Zadania

- [ ] Sprawdzić schemat 256 i sterownik MAME. Ustalić tor audio, ewentualne połączenie z wejściem cyfrowym oraz sposób regulacji głośności.
- [ ] Porównać profil 256 w EinsteinBus i module Einstein z ustalonymi połączeniami. Jeśli wejście prowadzi wyłącznie do toru audio, podłączyć odtwarzanie PCM do miksera tylko w tym profilu.
- [ ] Udostępnić wybór pliku i odtwarzanie przez moduł i MCP, jeśli potwierdzony tor tego wymaga. Zachować stan odtwarzania.

## Odbiór

- [ ] Odtworzyć znany WAV w profilu 256, sprawdzić próbki wyjściowe i zatrzymanie. Sprawdzić brak zmiany w TC-01.
- [ ] Testować wejście CPU wyłącznie po potwierdzeniu jego mapy w schemacie.

## Źródła

- [Opis Einstein 256](https://www.tatungeinstein.co.uk/front/256.htm)
- [Sterownik Einstein w MAME](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
