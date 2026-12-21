# Einstein — port użytkownika

## Stan

Port TC-01 udostępnia osiem linii danych PIO B, BRDY i /BSTB. Instrukcja sprzętowa, sekcja 3.2.11 i tabela C.2, przypisuje D0–D7 do pinów 2, 4, 6, 8, 10, 12, 14, 16 złącza M002, RDY do pinu 5 i /STB do pinu 11. PIO A obsługuje drukarkę przez M001. Model 256 nie udostępnia portu użytkownika w dekodowaniu MAME.

## Implementacja

- [x] Potwierdzono przypisanie PIO i sygnały złącza w MAME.
- [x] Wejście, wyjście, maska kierunku, impuls /BSTB, BRDY i stan zapisu są dostępne w magistrali.
- [x] Przerwania PIO przekazują zaprogramowany wektor do CPU. CTC ma pierwszeństwo przed PIO.
- [x] Panel TC-01 i kontrakt MCP udostępniają wejście, wyjście, maskę oraz BRDY. `user_port_set` przyjmuje `userPortValue` od 0 do 255, a `user_port_strobe` generuje impuls.
- [x] Testy obejmują kierunek, maskowanie, wektor, ACK, gotowość, zapis stanu i brak portu w modelu 256.

PIO modeluje przerwania i sygnały na poziomie operacji portowych. Tryb dwukierunkowy PIO A pozostaje uproszczony we wspólnym układzie PIO. Pełne łańcuchowanie stanów in-service i instrukcji RETI nie jest modelowane.

## Źródła

- [MAME Einstein](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
- [MAME userport pinout](https://github.com/mamedev/mame/blob/master/src/devices/bus/einstein/userport/userport.h)
- [MAME Z80 PIO](https://github.com/mamedev/mame/blob/master/src/devices/machine/z80pio.cpp)
- [Podręcznik sprzętowy TC-01](https://markfixesstuff.com/wp-content/uploads/2026/11/Tatung_Einstein_TC-01_Hardware_Manual.pdf)
