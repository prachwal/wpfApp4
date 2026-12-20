# Zapis kasety BBC

## Cel i zakres

BbcMicroBus.WriteIo przekazuje FE09 do Mc6850Acia.Write, a callback onTransmit obsługuje tylko RS-423. BbcUefTape jest odtwarzaczem UEF.

## Stan

Częściowo wdrożone. Zapis sygnału FSK do WAV, sterowanie w sesji i UI oraz stan nadajnika w snapshotach. Odtwarzanie WAV i weryfikacja SAVE z ROM pozostają do wykonania.

## Ustalenia techniczne

W trybie kasety Serial ULA FE10 bit 6=0 i bit 7 włącza silnik. MOS wysyła bajty przez FE09, stan TDRE jest w FE08 bit 1. Pilot UEF 0110 oraz dane 0100 muszą zachować synchronizację.

## Zadania

W callbacku transmisji rozdzielić kasetę i RS-423. Buforować bajty i odcinki pilota w czasie emulowanym, zapisać UEF jawnie w sesji. Zachować bufor i pozycję w stanie. Porównać przebieg z b-em i opisem MOS saveByteAToTapeAndUpdateCRC.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

MOS SAVE programu z CRC, rewind i LOAD do RAM; zatrzymany silnik i RS-423 nie dopisują danych.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://tobylobster.github.io/mos/mos/S-s19.html)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


