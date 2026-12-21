# SVI — modem SV-701

## Stan

Zakończono model rejestrowy i połączenie bajtowe z hostem. Testy obejmują mapę portów, przerwania, transmisję oraz zapis stanu.

## Sprzęt

[Schemat STM-CC4-H, arkusz 4](https://hansotten.file-hunter.com/uploads/files/STM-H_SVI701-805.pdf) wskazuje UART 8250 i modem MC14412. Dekoder 74LS32 oraz wejścia wyboru układu wyznaczają porty `20–27`. Bity A0–A2 wybierają rejestr UART. Przerwanie jest podłączone bezpośrednio do magistrali przez inwerter. DTR steruje przekaźnikiem linii, RI pochodzi z detektora dzwonienia, a DSR z detektora nośnej. Oscylator MC14412 dostarcza zegar 1 MHz. Schemat nie zawiera ROM-u. SV-805 używa osobnego zakresu `28–2F`.

## Obsługa i ograniczenia

Modem można podłączyć w panelu rozszerzeń. Transmisja jest modelowana na poziomie zdemodulowanych znaków. Tor analogowy FSK, sygnały telefoniczne i negocjacja połączenia nie są emulowane. Stan linii pochodzi z podłączonego urządzenia szeregowego.

## MCP

`set_expansion` obsługuje `sv-701`. Operacje `serial_*` przyjmują `serialPort=sv-701`; dla SV-805 należy użyć `sv-805`. Stan obu portów jest dostępny w `serialPorts`.

## Powiązane materiały

- [Dokumentacja SVI](../../machines/svi.md)
- [Mapa portów](https://www.samdal.com/svports.htm)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)
