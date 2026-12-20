# Sord M5 — zapis kasety

## Stan

Wdrożono rejestrację MIC i eksport WAV. Test magistrali sprawdza motor i restore. Próba ponownego odczytu programu przez CPU pozostaje do wykonania.

## Zakres

Port 0x50 bit 0 wyjście MIC, bit 1 steruje silnikiem. Rejestrować zbocza według zegara Z80, zachować przerwy i pilot.

## Pliki i implementacja

Obszar zmian: SordM5CassetteDeck.cs; SordM5Bus.cs.

`SordM5CassetteDeck.Load` dekoduje bloki H/D/E/F, `Advance` przełącza `Level`. MAME `sordm5_tap_load` w `src/lib/formats/sord_cas.cpp` generuje 1575/3150 Hz i bity startowe 1,0 przed 8 bitami danych. Format CAS nie ma procedury zapisu.

- [ ] W `SordM5Bus.Out` przechwycić MIC z bitu 0 portu 0x50 oraz stan silnika z bitu 1. Przekazywać czas zbocza do nowego rejestratora WAV PCM.
- [ ] W `SordM5CassetteDeck` zachować bufor, poziom i czas ostatniego zbocza w `SordM5TapeState`. Ustalić zachowanie przy nagrywaniu na istniejącej taśmie.
- [ ] Testować impulsy 1575/3150 Hz, pauzy silnika i restore. Nagranie programu odczytać ponownie przez CPU.

## Odbiór

- [ ] Nagranie diagnostyczne → ponowny odczyt przez CPU; zatrzymanie i przewinięcie; MCP zapis i ponowne montowanie.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dekoder CAS MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/sord_cas.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

