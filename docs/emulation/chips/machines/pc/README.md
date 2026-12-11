# Układy i kontrolery PC

## Cel i zakres

Indeks kontrolerów PC/XT/AT i adapterów, które były pominięte w poprzednim inwentarzu.

## Stan

🟠 Większość komponentów ma implementację i testy, ale ich istnienie nie jest równoznaczne z pełną zgodnością sprzętową.

## Komponenty

- DMA 8237/AT, PIC 8259, PIT 8253/8254, KBC 8042, RTC/CMOS MC146818 i UART 8250 — kod i dowody w [checkliście](../../checklist.md#pc).
- Sound Blaster 2.0, OPL2, PC Speaker, WD1003, XT-IDE, ATAPI CD-ROM oraz NE2000 — również w [checkliście](../../checklist.md#pc).
- CGA, MDA/Hercules, EGA, MCGA i VGA — szczegóły w [pc-vga.md](../../../pc-vga.md) oraz [pc-mcga.md](../../../pc-mcga.md); adaptery ujęte w checkliście.

## Ograniczenia

Karty PC są konfigurowane przez warstwę płyt/slotów; tożsamość adaptera obejmuje też mapowanie, BIOS i zgodę użytkownika dla sieci. Testy układów nie potwierdzają pełnej zgodności wszystkich płyt i kart.

## Wybrane źródła porównawcze

- [86Box `hdc_ide.c`](https://github.com/86Box/86Box/blob/master/src/disk/hdc_ide.c) — konkretna implementacja kontrolerów IDE.
- [MAME `cga.cpp`](https://github.com/mamedev/mame/blob/master/src/devices/bus/isa/cga.cpp) — implementacja adaptera CGA.

## Powiązane materiały

[NE2000](../../../ne2000.md), [ATAPI CD-ROM](../../../atapi-cdrom.md), [PC VGA](../../../pc-vga.md), [checklista](../../checklist.md).
