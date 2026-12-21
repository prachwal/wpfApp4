# MTX — zapis kasety

## Stan

Wdrożono rejestrację MIC i eksport WAV. Test diagnostyczny Z80 zapisuje sygnał i odczytuje zbocza przez CTC po montowaniu WAV. Test magistrali sprawdza silnik i odtworzenie stanu. Przez MCP oryginalny BASIC wykonał SAVE, NEW, LOAD i LIST. Lista zawierała `10 PRINT 12345`.

## Zakres

Port 0x03 udostępnia wyjście MIC. CTC 3 służy do odczytu; zapis wymaga rejestracji czasów zboczy.

## Pliki i implementacja

Obszar zmian: MtxTape.cs; MtxBus.cs; Modules.Mtx.

`MtxBus.Out` przekazuje bit 0 portu 0x03 do rejestratora podczas pracy silnika sterowanego przez 0x1F wartościami AA/55. W MEMU `tape.c` półokresy wynoszą 840 i 1680 taktów Z80 przy 4 MHz.

- [x] Porównać przebieg MIC z kodem MEMU i manualem MTX. Rejestrować zbocza według `MtxBus.ClockHz` podczas pracy silnika.
- [x] Zachować stan rejestratora w migawce magistrali, dodać jawny zapis WAV do modułu. Odtwarzanie korzysta z CTC 3.
- [x] ROM wykonał SAVE i LOAD z WAV. LIST potwierdził treść programu. Porównanie RAM przed SAVE, po NEW i po LOAD wykazało 33 przywrócone okna 16-bajtowe. Testy lokalne sprawdzają zatrzymanie i odtworzenie stanu.

## Odbiór

- [x] SAVE w ROM → WAV → NEW → LOAD → LIST przez MCP; testy lokalne silnika i migawki.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Opis czasów MEMU tape.c](https://geekychris.github.io/tools/memotech-mtx/)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

