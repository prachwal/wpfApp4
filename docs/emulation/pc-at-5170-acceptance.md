# PC/AT 5170 — odbiór AT00–AT14

## Cel i stan

Przegląd dowodów dla planu AT00–AT14. Odbiór dotyczy działania z lokalnymi
materiałami testowymi. ROM-y i obrazy dysków nie są częścią repozytorium.
AT11 pozostaje otwarte w zakresie firmware z potwierdzoną licencją.

## Wyniki

| Etap | Dowód i zakres |
|---|---|
| AT00 | Profil XT z EGA i dokumentacja lokalnego ROM-u opcji. Licencja lokalnego ROM-u pozostaje nieustalona. |
| AT01 | Testy instrukcji i trybu rzeczywistego 80286. Pełny audyt czasów instrukcji pozostaje osobnym zadaniem. |
| AT02–AT03 | PMODE i PMODE2 uruchomione z DOS, wyniki `PM OK` i `PM2 OK` w B8000h. Poprawka wejścia CPL=0 po LMSW w `1263763d`, poprawka transferu pośredniego w `d051c3af`. |
| AT04 | SingleStepTests 80286 z lokalnego korpusu MIT, pięć próbek na plik z wykluczeniami testu. Pełnego korpusu nie uruchomiono. |
| AT05–AT08 | Testy magistrali, A20, PIC/DMA, CMOS/RTC i 8042. Próba DOS `DIR` potwierdza wejście z klawiatury oraz odczyt katalogu. |
| AT09–AT10 | FreeDOS 1,2 MB osiągnął `A:\>` przez MCP, HDD osiągnął `C:\>`. Próba dyskietki w `scripts/check-pc-at-5170-floppy-mcp.py` sprawdza SHA256 i pracuje na kopii. |
| AT11 | Lokalny IBM BIOS 01/10/84 uruchamia DOS. `ATBIOS` potwierdza INT 15h/87h i 88h, `AT89` przejście do PM przez 89h. ROM nie jest redystrybuowany. |
| AT12 | Profil `pc5170-ega`, rozruch i `VER` przez MCP, obejrzany zrzut EGA 640×400. Testy PcAtSession/PcConfiguration 38/38. |
| AT13 | Programy DOS i XMS sprawdzone na kopii HDD, ChipDemos 617 passed i 2 skipped. Scenariusz Release `pc-at-idle`: pięć przebiegów po 3 mln taktów, 47,1–49,4 ms i 0 B alokacji w wątku. Zmiany w `b379fc86`. |
| AT14 | Audyt powyższych dowodów. Pełna zgodność sprzętowa i niezależny BIOS AT nie zostały potwierdzone. |

Walidacja rozwiązania `dotnet test WpfApp4.slnx --no-restore -m:1 -nr:false --nologo -v minimal`
zakończyła się wynikiem 244/244 w 10 projektach, bez ostrzeżeń i błędów.
Projekty poza rozwiązaniem sprawdzono osobno. PC uzyskał 475 zaliczonych
i 2 pominięte testy, a CPU 80286 120/120 z lokalnym korpusem SST.

## Ograniczenia

- Test SingleStep obejmuje próbkę trybu rzeczywistego. LOADALL i nieudokumentowane
  zachowania wymagają osobnej weryfikacji.
- Lokalny BIOS 01/10/84 nie obsługuje typu HDD 47. Dla próby 10 MB użyto geometrii
  306/4/17. Obrazy o innej geometrii wymagają zgodnego BIOS-u.
- Wynik czasu zależy od hosta. Pomiar bezczynności rejestruje faktyczne takty,
  czas ścienny i alokacje, a nie dokładność sprzętową każdego taktu.
- Wymóg BIOS-u z otwartą licencją pozostaje otwarty. Lokalny prototyp MIT
  b-dmitry1 osiągnął FreeDOS z HDD po zmianie obsługi EGA i geometrii,
  lecz pełna obsługa FDC oraz usług 87h/89h wymaga adaptacji i testów.

## Powiązane materiały

- [PC](machines/pc.md)
- [Programy DOS i pomiar bezczynności](../../tools/dos/pctest/README.md)
- [Próba rozruchu dyskietki przez MCP](../../scripts/check-pc-at-5170-floppy-mcp.py)
