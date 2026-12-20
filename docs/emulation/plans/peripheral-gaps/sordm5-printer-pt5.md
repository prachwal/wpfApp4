# Sord M5 — drukarka PT-5

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

PT-5 to drukarka termiczna. Obecny odbiornik bajtów Centronics nie odtwarza mechanizmu drukarki.

## Pliki i implementacja

Obszar zmian: SordM5Bus.cs; wspólne Devices.Printers.

MAME `m5.cpp` stanowi punkt odniesienia dla portów M5. `SordM5Bus` obecnie przekazuje bajt z 0x40 po strobe 0x50 do `PrinterByte`. Protokół drukarki termicznej PT-5 pozostaje niepotwierdzony.

- [ ] Ustalić z instrukcji PT-5 wymagany interfejs, komendy i status. Zweryfikować połączenia z PI-5.
- [ ] Dopiero po ustaleniu protokołu dodać odbiornik bajtów i stan mechanizmu do modułu SordM5; zachować istniejący Centronics.
- [ ] Odtworzyć znaną sekwencję tekstu i grafiki z instrukcji, sprawdzić BUSY i reset.

## Odbiór

- [ ] Próbki tekstu i grafiki z oryginalnego programu; sprawdzenie BUSY i resetu.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

