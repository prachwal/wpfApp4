# MTX — zapis kasety

## Stan

Wdrożono rejestrację MIC i eksport WAV. Test magistrali sprawdza motor i restore. Próba SAVE/LOAD z ROM pozostaje do wykonania.

## Zakres

Port 0x03 udostępnia wyjście MIC. CTC 3 służy do odczytu; zapis wymaga rejestracji czasów zboczy.

## Pliki i implementacja

Obszar zmian: MtxTape.cs; MtxBus.cs; Modules.Mtx.

`MtxTape.WriteSignal` przechowuje tylko `_output`; `MtxBus.Out` kieruje do niego bit 0 portu 0x03. Silnik jest sterowany przez 0x1F wartościami AA/55. W MEMU `tape.c` półokresy wynoszą 840 i 1680 taktów Z80 przy 4 MHz. Porównać je z przebiegiem zapisu przed wyborem formatu wyjściowego.

- [ ] Porównać przebieg MIC z kodem MEMU i manualem MTX. Rejestrować zbocza według `MtxBus.ClockHz` podczas pracy silnika.
- [ ] Rozszerzyć `MtxTapeSnapshot` o stan zapisu, dodać jawny zapis WAV do modułu. Nie zmieniać odtwarzania CTC 3.
- [ ] ROM wykonuje SAVE, a plik WAV wraca przez konstruktor `MtxTape` z `wav=true`. Porównać RAM po LOAD. Sprawdzić zatrzymanie i odtworzenie stanu.

## Odbiór

- [ ] SAVE w ROM → zapis → ponowne LOAD i porównanie RAM; test motor off i MCP.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Opis czasów MEMU tape.c](https://geekychris.github.io/tools/memotech-mtx/)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

