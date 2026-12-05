# Podgląd muzyki w Volkov Commanderze

`VC.EXT` (Enter) i `VCVIEW.EXT` (F3) to oryginalne pliki z obrazu `images/ibm-pc-5150/freedos-hdd-10mb.img` z dopisanymi liniami:

    imf:	@C:\PLAYER.EXE !:!\!.!
    wlf:	@C:\PLAYER.EXE !:!\!.!
    raw:	@C:\PLAYER.EXE !:!\!.!
    rad:	@C:\PLAYER.EXE !:!\!.!
    amd:	@C:\PLAYER.EXE !:!\!.!

Makra `!:!\!.!` przekazują PLAYER pełną ścieżkę do zaznaczonego pliku. Enter i F3 działają także wtedy, gdy plik leży w innym katalogu niż bieżący katalog DOS; Esc wraca do VC.

Instalacja na obrazie (lokalny, poza gitem):

    python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img PLAYER.EXE=tools/adlibplayer/PLAYER.EXE VC/VC.EXT=tools/adlibplayer/vc/VC.EXT VC/VCVIEW.EXT=tools/adlibplayer/vc/VCVIEW.EXT

Test: `AdLibPlayerFolderTests` (nawigacja po katalogach w playerze, argument ze ścieżką, Enter i F3 w VC).
