# PC/AT 5170 — odbiór AT00–AT14

## Cel i stan

Przegląd dowodów dla planu AT00–AT14. Odbiór dotyczy działania z lokalnymi
materiałami testowymi. ROM-y i obrazy dysków nie są częścią repozytorium.
AT11 obejmuje lokalny BIOS IBM i opcjonalną budowę Atlas286 z licencją MIT.

## Wyniki

| Etap | Dowód i zakres |
|---|---|
| AT00 | Profil XT z EGA i dokumentacja lokalnego ROM-u opcji. Licencja lokalnego ROM-u pozostaje nieustalona. |
| AT01 | Testy instrukcji i trybu rzeczywistego 80286. Pełny audyt czasów instrukcji pozostaje osobnym zadaniem. |
| AT02–AT03 | PMODE i PMODE2 uruchomione z DOS, wyniki `PM OK` i `PM2 OK` w B8000h. Poprawka wejścia CPL=0 po LMSW w `1263763d`, poprawka transferu pośredniego w `d051c3af`. |
| AT04 | SingleStepTests 80286 z lokalnego korpusu MIT. Pełny przebieg funkcjonalny trybu rzeczywistego opisano w sekcji T23 poniżej. |
| AT05–AT08 | Testy magistrali, A20, PIC/DMA, CMOS/RTC i 8042. Próba DOS `DIR` potwierdza wejście z klawiatury oraz odczyt katalogu. |
| AT09–AT10 | FreeDOS 1,2 MB osiągnął `A:\>` przez MCP, HDD osiągnął `C:\>`. Próba dyskietki w `scripts/check-pc-at-5170-floppy-mcp.py` sprawdza SHA256 i pracuje na kopii. |
| AT11 | Lokalny IBM BIOS 01/10/84 uruchamia DOS. `ATBIOS` potwierdza INT 15h/87h i 88h, `AT89` przejście do PM przez 89h. Źródłowy Atlas286 PB686 z MIT buduje się przy użyciu NASM 3.02 i przechodzi ten sam test na kopii lokalnego HDD. Szczegóły w [opisie Atlas286](pc-at-atlas286.md). |
| AT12 | Profil `pc5170-ega`, rozruch i `VER` przez MCP, obejrzany zrzut EGA 640×400. Testy PcAtSession/PcConfiguration 38/38. |
| AT13 | Programy DOS i XMS sprawdzone na kopii HDD, ChipDemos 617 passed i 2 skipped. Scenariusz Release `pc-at-idle`: pięć przebiegów po 3 mln taktów, 47,1–49,4 ms i 0 B alokacji w wątku. Zmiany w `b379fc86`. |
| AT14 | Audyt powyższych dowodów. Atlas286 PB686 przeszedł test opt-in 1/1 i próbę MCP z DOS oraz INT 15h/87h, 88h i 89h. POST zgłasza nieprawidłowe opcje Atlas i wczytuje domyślne. Pełna zgodność sprzętowa nie została potwierdzona. |

Walidacja rozwiązania `dotnet test WpfApp4.slnx --no-restore -m:1 -nr:false --nologo -v minimal`
zakończyła się wynikiem 244/244 w 10 projektach, bez ostrzeżeń i błędów.
Projekty poza rozwiązaniem sprawdzono osobno. PC uzyskał 475 zaliczonych
i 2 pominięte testy, a CPU 80286 120/120 z lokalnym korpusem SST.

## T23 — zgodność 80286

Pełny przebieg funkcjonalny [SST 80286](https://github.com/SingleStepTests/80286/tree/9cfe9fa10a10738dc41c9c3f7c3402ec052d6642)
trybu rzeczywistego objął 1 472 993 zaliczone przypadki i 0 błędów.
Pominięto 3 przypadki z listy wycofań upstream i 4 lokalnie opisane anomalie
przechwytywania. Jeden plik instrukcji FPU pominięto w tym zestawie CPU.
Maski uwzględniają niezdefiniowane flagi instrukcji mnożenia, dzielenia,
przesunięć i obrotów. Wynik nie obejmuje czasów instrukcji ani pełnego trybu
chronionego. Przebieg wymaga lokalnego korpusu z plikiem `revocation_list.txt`.
W PowerShell ustaw `WPFAPP_SST286` na katalog `v1_real_mode`, a następnie
`EMU_FULL_CONFORMANCE=1` i uruchom testy projektu
`tests/Emulation/WpfApp4.Emu.Cpu.I80286.Tests` w konfiguracji Release.

Testy regresji sprawdzają ograniczenia [LOADALL](https://www.pcjs.org/documents/manuals/intel/80286/loadall/)
dotyczące CPL i bitu PE oraz reset CPU przez 8042 z zachowaniem CMOS 0Fh i RAM.
Próby MCP z lokalnym IBM BIOS i FreeDOS potwierdziły PMODE, PMODE2,
INT 15h/87h, 88h i 89h oraz alokację i transfer XMS przez FDXMS286.
FDXMS286 jest zamiennikiem XMS dla 286. Oryginalny HIMEM.SYS, Windows 3.0
standard/RTM i rzeczywisty extender DOS nie zostały sprawdzone z powodu braku
zweryfikowanych lokalnych materiałów. PMODE/PMODE2 są programami diagnostycznymi.

Weryfikacja dostępnych alternatyw nie dostarczyła hosta DPMI dla 286.
[DPMIONE 0.91](https://github.com/sudleyplace/DPMIONE) ma licencję GPL-3.0,
lecz wymaga CPU 386+. [f/One286](https://github.com/fone32/extenders/tree/master/fone286)
wymaga hosta z usługami DPMI 16-bit. Repozytorium nie zawiera licencji,
a źródło wskazuje copyright. [HX](https://github.com/Baron-von-Riedesel/HX/blob/master/Src/HDPMI/INIT.ASM)
wymaga CPU 386+ również dla hosta HDPMI16. FreeDOS [HIMEMX](https://help.fdos.org/en/hhstndrd/base/himemx.htm)
wymaga 386+, więc w próbie użyto lokalnego [FDXMS286](https://help.fdos.org/en/hhstndrd/base/fdxms286.htm).
Brak zgodnej, zweryfikowanej licencyjnie pary extendera i hosta pozostawia
ten warunek T23 otwarty.

## Ograniczenia

- Nieudokumentowane zachowania i pełna zgodność trybu chronionego wymagają
  osobnej weryfikacji poza korpusem SST trybu rzeczywistego.
- Lokalny BIOS 01/10/84 nie obsługuje typu HDD 47. Dla próby 10 MB użyto geometrii
  306/4/17. Obrazy o innej geometrii wymagają zgodnego BIOS-u.
- Wynik czasu zależy od hosta. Pomiar bezczynności rejestruje faktyczne takty,
  czas ścienny i alokacje, a nie dokładność sprzętową każdego taktu.
- Atlas286 PB686 nie jest BIOS-em opracowanym dla IBM 5170. Rozruch i wybrane
  usługi INT 15h nie potwierdzają pełnej zgodności urządzeń i usług BIOS-u.

## Powiązane materiały

- [PC](machines/pc.md)
- [Atlas286](pc-at-atlas286.md)
- [Programy DOS i pomiar bezczynności](../../tools/dos/pctest/README.md)
- [Próba rozruchu dyskietki przez MCP](../../scripts/check-pc-at-5170-floppy-mcp.py)
