# Drukarki Commodore i Epson — renderowanie wydruków

Status: **biblioteka `WpfApp4.Emu.Devices.Printers` przeniesiona z c64print i sprawdzona testami jednostkowymi**. Zgodności ze sprzętem nie sprawdzono (patrz „Czego nie wiemy”). Podłączenie do maszyn opisują kolejne sekcje tego pliku, w miarę jak powstają.

## Skąd pochodzi kod

Parsery pochodzą z repozytorium `prachwal/c64print` (licencja MIT, ten sam autor; commit `3907c8e`, 2026-12-01). Przeniesione zostały:

| Z c64print | Tutaj |
|---|---|
| `Mps801` (w `Interpreter.cs`), `Mps803Parser`, `Nl10Parser`, `Fx80Parser` (FX-80 i FX-100), `Plotter1520` | `src/Emulation/WpfApp4.Emu.Devices.Printers` |
| `PrinterSession` (wydruk w kawałkach) | bez zmian |
| testy parserów i sesji | `tests/Emulation/WpfApp4.Emu.Devices.Printers.Tests` (61 testów) |

Zmiana: **SkiaSharp zastąpiony własnym rastrem** `PageBitmap` (paleta 8-bitowa: papier, tusz i pisaki plotera) z zapisem PNG. Parsery potrzebowały tylko wypełniania prostokątów, grubych linii przerywanych i pliku PNG, więc aplikacja nie zyskała nowej zależności ani natywnych bibliotek. Plotter nie jest już antyaliasowany, więc jego PNG różni się od oryginału na krawędziach linii.

Nie przeniesiono: wiersza poleceń, eksportu PDF i SVG, formatów wejściowych VICE (`vice-centronics`, `vice-rs232`, `events-json` plotera działa przez `Plotter1520.RenderJson` i `RenderEvents`), serwera modemu (aplikacja ma własny `ModemPeripheral`) i profili pamięci masowej VICE (REU, EasyFlash, IDE64).

## Co jest renderowane

Wydruk powstaje po zakończeniu zadania: `PrinterSession` zbiera bajty, a `Complete()` zwraca strony jako PNG oraz listę diagnostyk (z przesunięciem bajtu). To nie jest podgląd na żywo.

| Profil | Zakres | Uwagi |
|---|---|---|
| MPS-801 | adres wtórny 0 i 7, tryb tekstowy i biznesowy, grafika bitowa `CHR$(8)` z powtórzeniami `CHR$(26)`, pozycjonowanie `CHR$(16)` i `ESC CHR$(16)`, odwrócenie, cudzysłów | kroje znaków to własne przybliżenia 5×7, nie ROM drukarki |
| MPS-803 | podzbiór z instrukcji: 80 kolumn tekstu (6 lub 8 LPI), 480 kolumn grafiki, tryby lokalne | instrukcja jest niespójna co do odstępu w grafice (9 LPI w tekście, 7/72 cala w dodatku A); przyjęto dodatek A |
| Star NL-10 z kartridżem Commodore | podzbiór wyprowadzony z VICE: grafika 7-pinowa, `ESC K/L/Y/Z`, tryby CBM i ASCII | **niezweryfikowany**: instrukcji kartridża nie ma; nie wnioskuj z niego o ogólnej zgodności ESC/P |
| Epson FX-80 i FX-100 | znaki sterujące, rozmiary i style znaków, tabulatory, margines, długość formularza, grafika `ESC K/L/Y/Z/*/^`, własne znaki w RAM, zestawy krajowe | brak ROM-u znaków: `ESC :` kopiuje przybliżenie |
| Commodore 1520 | adresy wtórne 0–7: tekst, ruch i rysowanie, cztery pisaki, rotacja, kreskowanie, reset | czcionka z kresek to przybliżenie; papier obcięty do 96 mm |

Nieznana sekwencja `ESC` o nieznanej długości kończy parsowanie z błędem, bo nie da się bezpiecznie odzyskać synchronizacji. Tryb `Strict` przerywa już na pierwszym błędzie.

## Czego nie wiemy

- Żaden parser nie był porównany z prawdziwą drukarką ani z wydrukiem referencyjnym z VICE. Testy są autorskie i ustalają tylko brak regresji.
- Znaki to przybliżenia; nie ma w repozytorium ROM-ów drukarek ani ich czcionek i nie wolno ich dodawać bez sprawdzenia prawa do rozpowszechniania.
- Surowy zapis nie zachowuje zmian adresu wtórnego IEC. Przy podłączeniu do maszyny adres wtórny jest znany, więc ten problem dotyczy tylko plików.

## Źródła

Instrukcje i dokumentacja, które posłużyły do implementacji (nie kopiujemy ich treści):

1. Commodore MPS-801 Printer User's Manual — <https://project64.c64.org/Hardware/Peripherals/mps801.txt>
2. Epson FX-80 User's Manual — <https://files.support.epson.com/pdf/fx80__/fx80__u1.pdf>
3. Commodore MPS-803 Printer User's Guide — <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/MPS-803_Printer_Users_Guide.pdf>
4. Commodore 1520 Printer/Plotter User's Manual — <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/CBM-1520-PrinterPlotter-Manual.pdf>
5. Star NL-10 Users Manual — <https://archive.org/details/smnl10um>
6. Sterowniki drukarek VICE (`drv-mps803.c`, `drv-nl10.c`, `drv-1520.c`) — tylko jako odniesienie do zachowania; VICE jest na licencji GPL-2.0-or-later, **żaden kod, ROM ani czcionka nie zostały skopiowane**.
