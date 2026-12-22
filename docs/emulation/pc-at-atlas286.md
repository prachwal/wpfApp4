# Atlas286 jako opcjonalny BIOS PC/AT

## Cel i zakres

Profil 5170 może jawnie wybrać BIOS Atlas286 z lokalnego obrazu PB686.
Domyślny wybór BIOS-u IBM pozostaje bez zmian. Atlas286 jest projektem
[BarelyBooting](https://github.com/BarelyBooting/Atlas286/tree/42ad5d593d7dc2a74fa07cbe92c81dc92f9d3188),
udostępnionym na [licencji MIT](atlas286-license.txt), Copyright (c) 2026 Tony Atkins.
Dokumentacja upstream ma osobną licencję CC BY 4.0. PB686 jest płytą docelową
Atlas286, a nie oryginalnym IBM 5170. Wynik rozruchu nie potwierdza pełnej
zgodności sprzętowej z 5170.

## Budowa lokalna

Skrypt wymaga Git, Pythona i NASM 3.02. Pobierz źródła z upstream i zachowaj
przypięty commit. Skrypt tworzy tymczasową kopię, buduje wydanie PB686,
sprawdza manifest i zapisuje nowy plik 64 KiB. Nie nadpisuje istniejącego pliku.

```powershell
git clone --branch v0.9.0-rc.1 https://github.com/BarelyBooting/Atlas286.git atlas286
python scripts/build_atlas286.py --checkout atlas286 --nasm C:\tools\nasm.exe --output roms/ibm-pc-at-5170/atlas286-pb686-bios.rom
```

Weryfikowany commit to `42ad5d593d7dc2a74fa07cbe92c81dc92f9d3188`.
Próba wydania dała SHA256 `8537837f8ac1e468aec2eaf530d696ffe35228c6709d468568986133d34fcb47`.
Obraz jest lokalny. Przy ewentualnym rozpowszechnianiu należy dołączyć
informację o prawach autorskich i tekst licencji MIT.

## Uruchomienie i test

W konfiguracji profilu 5170 wybierz Atlas286 w polu BIOS. Plik musi istnieć
w `roms/ibm-pc-at-5170/`; brak pliku zatrzymuje start. Przez MCP wybierz profil
`pc5170-ega`, ustaw BIOS `atlas286` w konfiguracji i uruchom maszynę.
EGA wymaga własnego lokalnego ROM-u opcji. Obraz dysku DOS również dostarcza
użytkownik. Żaden z tych plików nie jest dołączony do repozytorium.

Próba MCP z profilem `pc5170-ega` i kopią HDD osiągnęła `C:\>`.
`ATBIOS` pokazał 0400 KiB dla INT 15h/88h i `INT15/87 OK`, a `AT89`
wyświetlił `PM89 OK`. POST zgłosił `CMOS settings valid; Atlas options invalid,
defaults loaded. Check Setup.`. Domyślne opcje Atlas zostały załadowane.

Test opt-in `PcAtAtlas286Tests` kopiuje wskazany dysk do katalogu tymczasowego.
Dysk musi zawierać FreeDOS oraz programy `ATBIOS.EXE` i `AT89.EXE` opisane
w [programach DOS](../../tools/dos/pctest/README.md). Ustaw `WPFAPP4_ATLAS286_BIOS`
na zbudowany ROM, a `WPFAPP4_ATLAS286_HDD` na lokalny obraz. Test wymaga też
lokalnego ROM-u EGA i sprawdza prompt, INT 15h/87h, 88h i 89h.

```powershell
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/WpfApp4.Emu.Machines.Pc.Tests.csproj -c Release --filter FullyQualifiedName~PcAtAtlas286Tests
```

Bez lokalnych plików test jest pomijany. Obsługa pozostałych usług BIOS-u,
dokładność czasowa i zgodność wszystkich kart PB686 wymagają osobnych prób.
