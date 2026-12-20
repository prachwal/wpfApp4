# Deluxe RS-232 Program Pak dla CoCo

## Stan
Częściowo wdrożone. Opcjonalny Pak udostępnia ACIA, lokalny ROM i wspólny port szeregowy. Odbiór z rzeczywistym ROM-em pozostaje do sprawdzenia. Wymagany jest plik roms/coco/rs232.rom o rozmiarze 4096 bajtów. Współistnienie z dyskiem wymaga Multi-Pak.

## Zakres
CoCoSerialPort emuluje programowy port szeregowy PIA. Deluxe RS-232 Program Pak jest osobnym kartridżem z ACIA 6551 i ROM-em. Obsługa wymaga rozstrzygnięcia współistnienia z kontrolerem dysku.

## Źródła techniczne
- [MAME coco_rs232.cpp](https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_rs232.cpp) pokazuje urządzenie, dekodowanie i połączenia linii.
- [MAME coco12.cpp](https://github.com/mamedev/mame/blob/master/src/mame/trs/coco12.cpp) pokazuje również wariant Deluxe CoCo. Jego mapy nie należy automatycznie przenosić na kartridż.
- [Mapa sprzętowa CoCo](https://www.lomont.org/software/misc/coco/Lomont_CoCoHardware_2.pdf) podaje FF68–FF6B dla Program Pak.
- [Lista ROM MAME](https://github.com/mamedev/mame/blob/master/hash/coco_cart.xml) identyfikuje ROM 26-2226 o rozmiarze 4 KiB.

## Zadania
- [ ] Zweryfikować dekodowanie adresów, kolejność rejestrów i połączenie IRQ według schematu oraz MAME.
- [x] Podłączyć istniejący Mos6551 jako opcjonalną ekspansję. Udostępnić rejestry pod FF68–FF6B oraz lokalny ROM.
- [ ] Połączyć TX/RX i linie sterujące ze wspólnym interfejsem serial. Sprawdzić drogę IRQ do CPU i ograniczenia istniejącego modelu 6551.
- [x] Wykluczyć jednoczesne podłączenie kontrolera dysku. Multi-Pak pozostaje poza zakresem.
- [x] Zapisać stan ACIA i ROM-u. Dodać sterowanie ekspansją oraz widoczność portu w MCP.
- [x] Testować mapowanie rejestrów i odtworzenie stanu.
- [ ] Sprawdzić IRQ, transmisję w obu kierunkach i rozruch rzeczywistego ROM-u oraz pętlę zwrotną przez MCP.

