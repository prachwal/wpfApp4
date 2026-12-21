# MTX — FDX i HDX

## Stan

Dodano kontroler FDCX1 z DMA i mapą portów FDX oraz wybór FDX w sesji MTX512 i MCP. Rozruch z oryginalnym CP/M i protokół HDX pozostają otwarte.

## Zakres

FDX i HDX wymagają Communications Board. SDX na 0x10–0x14 jest osobnym rozwiązaniem.

Karta komunikacyjna jest domyślnie podłączona. Jej odłączenie wyłącza oba kanały szeregowe i uniemożliwia podłączenie FDX. MCP i testy magistrali potwierdzają przełączanie karty oraz zależność FDX.

## Ustalenia

Specyfikacja opisuje osobną płytę FDX z WD1791 i kontrolerem DMA oraz do czterech napędów SASI. MEMU w `src/memu/memu.c` oznacza porty 0x40–0x47 jako nieobsługiwany „SJM's FDX FDC”. Wsparcie `-fdxb` w `cpm.c` łata procedury CP/M i nie emuluje kontrolera. Zakres portów wymaga potwierdzenia schematem przed przypisaniem rejestrów i DMA. Nie ustalono protokołu dysku HDX.

Instrukcja techniczna FDX opisuje domyślną bazę `40h`. Porty 40–43 zapisują rejestry FD1791, 44 udostępnia status i sterowanie, 46–47 zapisują adres DMA. Port 45 jest opisany jako zmiana wyboru napędu, bez dalszej specyfikacji. Wbrew komentarzowi MAME wybór napędu jest w bitach 0–2 portu 44. Bity 3–7 sterują gęstością, trybem napędu, DMA, zapisem i stroną. Status zawiera ustawienia napędu, INT, DRQ i READY. Baza jest ustawiana sprzętowo przez zworki.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx.

[Katalog MEMU](https://github.com/Memotech-Bill/MEMU/tree/main/run_time/roms) zawiera `boot-type07.rom` i `sdx-type07.rom` po 8192 B. Kod MEMU rozróżnia obsługę SDX i FDXB. Samo podobieństwo rozmiaru nie identyfikuje obrazu jako bootstrapu FDX. Licencja Unlicense w README obejmuje kod MEMU; licencja tych ROM-ów wymaga osobnego potwierdzenia.

Manual serwisowy MTX opisuje magistralę dyskową Communications Board dla FDX/HDX. SDX używa portów 0x10–0x14, a FDX portów 0x40–0x47.

Odczyt rejestrów WD1791 pod 0x40–0x43 obejmuje status, ścieżkę, sektor i dane. Test Z80 odczytuje sektor przez DRQ bez DMA oraz sprawdza osobno rejestry ścieżki i sektora.

Testy odtwarzają również stan odczytu i zapisu przez DRQ po przesłaniu 17 bajtów sektora.

`python scripts/check-mtx-fdx-mcp.py` wykonuje odczyt i zapis przez DRQ w uruchomionej aplikacji oraz sprawdza zapisane bajty. Skrypt tworzy diagnostyczny ROM wyłącznie wtedy, gdy nie istnieje `fdx.rom`.

[FUZIX](https://github.com/EtchedPixels/FUZIX/blob/master/Kernel/platform/platform-mtx/README) wymienia kontroler FDX SASI/DMA jako nieobsługiwany. Jego sterownik IDE/PPIDE dotyczy innych adapterów i nie potwierdza protokołu HDX.

- [ ] Zbadać sterowniki HDX w MEMU oraz schematy. Protokół HDX wymaga potwierdzenia.
- [x] Udostępnić osobne mapowanie FDX, bootstrap i lokalny `roms/mtx/fdx.rom` (8 KiB) w sesji. Magistrala rozdziela FDX i SDX, test CPU sprawdza DMA oraz odtworzenie transferu. Instrukcja FDX, s. 3–4, opisuje początkowe okno 0000–7FFF i kopię bootstrapu w F000.
- [x] Odtworzyć transfer FDX podczas odczytu i zapisu przez DRQ oraz podczas DMA.
- [ ] Sprawdzić rozruch CP/M z FDX i odczyt/zapis na HDX.

## Odbiór

- [ ] Rozruch CP/M FDX i odczyt/zapis na HDX z legalnymi lokalnymi obrazami; odrębne testy portów.

Testy lokalne obejmują syntetyczny bootstrap, DMA i odtworzenie transferu. MCP potwierdza podłączenie FDX, cztery napędy oraz wykonanie diagnostycznego ROM-u. Oryginalny rozruch CP/M nie został potwierdzony.

FDX udostępnia cztery napędy w panelu. Obrazy ImageDisk (`.imd`) zachowują kolejność sektorów i rozmiar sektora dla każdej ścieżki. Obsługiwane są sektory zwykłe i skompresowane o rozmiarze 128–1024 B z kolejnymi numerami od 1. Brakujące, uszkodzone i oznaczone jako usunięte sektory są odrzucane. Obrazy surowe `.dsk` zachowują dotychczasową geometrię 256 B.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Instrukcja techniczna FDX, rozdział 2](http://primrosebank.net/computers/mtx/documents/FDX/FDX_Technical.pdf)
- [Dekodowanie portów w MEMU](https://github.com/Memotech-Bill/MEMU/blob/main/src/memu/memu.c)
- [Obsługa CP/M w MEMU](https://github.com/Memotech-Bill/MEMU/blob/main/src/memu/cpm.c)
- [Mapowanie w MAME](https://github.com/mamedev/mame/blob/master/src/mame/memotech/mtx.cpp)
- [Sterownik dysków MTX w FUZIX](https://github.com/EtchedPixels/FUZIX/tree/master/Kernel/platform/platform-mtx)
- [Specyfikacja techniczna MTX, opis płyty WD1791 i DMA](https://static1.squarespace.com/static/668031d72eeda76df26fd015/t/69f8bb6ba44f9a297997a871/1777908588347/MTX%2BMemotech%2BMTX%2Bseries%2B-%2Btechnical%2Bspecification.pdf)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

