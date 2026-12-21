# Deluxe RS-232 Program Pak dla CoCo

## Stan
Częściowo wdrożone. Opcjonalny Pak udostępnia ACIA, lokalny ROM i wspólny port szeregowy. Oryginalny ROM uruchomił menu i terminal w MCP. Wymagany jest plik roms/coco/rs232.rom o rozmiarze 4096 bajtów. Współistnienie z dyskiem wymaga Multi-Pak.

Test MCP z lokalnym BASIC 1.3 i diagnostycznym ROM-em Pak przeszedł. Program uruchomiony poleceniem `EXEC &HC000` odebrał `Z`, odesłał je i zapisał `5A` pod `0060h`. Oryginalny ROM 26-2226 wyświetlił menu, po BREAK wysłał `Q` i wyświetlił echo. Test odtwarza `python -u scripts/check-local-peripheral-roms-mcp.py`.

[Katalog MAME](https://github.com/mamedev/mame/blob/master/hash/coco_cart.xml#L3070) podaje 4096 B, CRC32 `D990E1F9` i SHA-1 `3FAD25F3462A0B581B9C182AC11AD90C8FA08CB6`. Licencja obrazu z archiwum pozostaje niepotwierdzona. `scripts/rom-readiness.py` sprawdza CRC lokalnego `rs232.rom`.

## Zakres
CoCoSerialPort emuluje programowy port szeregowy PIA. Deluxe RS-232 Program Pak jest osobnym kartridżem z ACIA 6551 i ROM-em. Obsługa wymaga rozstrzygnięcia współistnienia z kontrolerem dysku.

## Źródła techniczne
- [MAME coco_rs232.cpp](https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_rs232.cpp) pokazuje urządzenie, dekodowanie i połączenia linii.
- [MAME coco12.cpp](https://github.com/mamedev/mame/blob/master/src/mame/trs/coco12.cpp) pokazuje również wariant Deluxe CoCo. Jego mapy nie należy automatycznie przenosić na kartridż.
- [Mapa sprzętowa CoCo](https://www.lomont.org/software/misc/coco/Lomont_CoCoHardware_2.pdf) podaje FF68–FF6B dla Program Pak.
- [Lista ROM MAME](https://github.com/mamedev/mame/blob/master/hash/coco_cart.xml) identyfikuje ROM 26-2226 o rozmiarze 4 KiB.

## Zadania
- [x] Zweryfikować dekodowanie adresów, kolejność rejestrów i połączenie IRQ według mapy sprzętowej oraz MAME.
- [x] Podłączyć istniejący Mos6551 jako opcjonalną ekspansję. Udostępnić rejestry pod FF68–FF6B oraz lokalny ROM.
- [x] Połączyć TX/RX i linie sterujące ze wspólnym interfejsem serial. Test programu 6809 sprawdza przerwanie FIRQ, odbiór i odesłanie bajtu przy zgodnej prędkości 9600 8N1.
- [x] Wykluczyć jednoczesne podłączenie kontrolera dysku. Multi-Pak pozostaje poza zakresem.
- [x] Zapisać stan ACIA i ROM-u. Dodać sterowanie ekspansją oraz widoczność portu w MCP.
- [x] Testować mapowanie rejestrów i odtworzenie stanu.
- [x] Sprawdzić uruchomienie rzeczywistego ROM-u oraz pętlę zwrotną przez MCP. IRQ i transmisję w obu kierunkach sprawdza test `Rs232ReceiveInterruptReachesCpuAndEchoesThroughAcia`.

