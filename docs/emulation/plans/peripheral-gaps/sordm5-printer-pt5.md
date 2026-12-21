# Sord M5 — drukarka PT-5

## Stan

Instrukcja BASIC-F wymienia PT-5 obok innych drukarek Centronics. Test Z80 sprawdza oczekiwanie na BUSY i przekazanie bajtów, również z ustawionym najstarszym bitem. Stan magistrali zachowuje zatrzaśnięty bajt i BUSY przy odtwarzaniu. Protokół mechanizmu termicznego PT-5 pozostaje niepotwierdzony.

## Zakres

PT-5 to drukarka termiczna. Obecny odbiornik bajtów Centronics nie odtwarza mechanizmu drukarki.

## Pliki i implementacja

Obszar zmian: SordM5Bus.cs; wspólne Devices.Printers.

MAME `m5.cpp` potwierdza BUSY na bicie 1 portu `0x50` i strobe na bicie 0. `SordM5Bus` przekazuje bajt z `0x40` po zboczu strobe. BASIC-F rozróżnia `PRT:` i `PRI:` z zachowaniem znaków inwersyjnych. Dekodowanie grafiki PT-5 wymaga dalszej dokumentacji.

- [x] Instrukcja BASIC-F potwierdza połączenie PT-5 przez Centronics. PI-5 służy do podłączenia FD-5.
- [ ] Ustalić komendy i status mechanizmu z instrukcji PT-5.
- [ ] Dopiero po ustaleniu protokołu dodać odbiornik bajtów i stan mechanizmu do modułu SordM5; zachować istniejący Centronics.
- [ ] Odtworzyć znaną sekwencję tekstu i grafiki z instrukcji, sprawdzić BUSY i reset.

## Odbiór

- [ ] Próbki tekstu i grafiki z oryginalnego programu; sprawdzenie BUSY i resetu.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)
- [Instrukcja BASIC-F, opis drukarki](https://www.8bity.cz/files/Sord/Sord_Basic-F_CZ.pdf#page=12)

