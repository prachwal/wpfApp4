# Einstein — port użytkownika

## Stan

Wejście, wyjście, strobe i snapshot PIO są dostępne w magistrali. Integracja przerwań i obsługi MCP pozostaje do wykonania.

## Zakres

Manual TC-01 wymienia user I/O. Zakres istniejącego mapowania wymaga audytu.

## Pliki i implementacja

Obszar zmian: EinsteinBus.cs; Modules.Einstein.

`EinsteinBus.In/Out` przestawia bity adresu 0x30–33 na rejestry `Z80Pio`; `Pio.PortBInput` jest obecnie nadpisywany stanem drukarki. MAME `einstein.cpp` i schemat TC-01 są źródłami dekodowania PIO.

- [ ] Potwierdzić, które linie PIO są wyprowadzone na user I/O i które zajmuje drukarka. Nie nadpisywać linii użytkownika przy odczycie statusu drukarki.
- [ ] Dodać stan wejść i wyjść do magistrali oraz kontraktu sesji tylko dla potwierdzonych linii; uwzględnić kierunek i przerwania PIO.
- [ ] Test trybów PIO, maskowania wejścia i ACK; MCP odczytuje wejścia po zmianie i przywróceniu stanu.

## Odbiór

- [ ] Program testowy ustawia kierunek, odczytuje wejścia i zapisuje wyjścia; MCP obserwuje stan.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
- [Dokumentacja sprzętowa](https://markfixesstuff.com/wp-content/uploads/2026/11/Tatung_Einstein_TC-01_Hardware_Manual.pdf)

