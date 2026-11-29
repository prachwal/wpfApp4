# Commodore PET (2001, 4032, 8032, 8096)

Port z `wpf-app` (`WpfApp.Emu.Machines/Pet`). SuperPET przychodzi osobno (T08).

## ROM-y

Tylko lokalnie w ignorowanym przez git `roms/pet/`; nie są częścią repozytorium (prawa należą do ich właścicieli).

| Plik | Rozmiar | CRC32 |
| :--- | ---: | :--- |
| `pet-2001-8-basic.bin` | 8192 | AFF78300 |
| `pet-2001-8-editor.bin` | 2048 | 9E1C5CEA |
| `pet-2001-8-kernal.bin` | 4096 | F0186492 |
| `pet-2001-32-basic.bin` | 8192 | CF35E68B |
| `pet-2001-32-editor.bin` | 2048 | E459AB32 |
| `pet-2001-32-kernal.bin` | 4096 | F02238E2 |
| `pet-4032-basic.bin` | 12288 | 2A940F0A |
| `pet-4032-editor.bin` | 2048 | 3370E359 |
| `pet-4032-kernal.bin` | 4096 | CC5298A1 |
| `pet-8032-basic.bin`, `pet-8096-basic.bin` | 12288 | 2A940F0A |
| `pet-8032-editor.bin`, `pet-8096-editor.bin` | 2048 | 845A44E6 |
| `pet-8032-kernal.bin`, `pet-8096-kernal.bin` | 4096 | CC5298A1 |
| `pet-characters-1.bin` (2001) | 2048 | 54F32F45 |
| `pet-characters-2.bin` (4000/8000) | 2048 | D8408674 |

## Sprzęt i różnice względem źródła

- Obraz to zawsze klatka 640×450: linie podwojone, w modelach 40-kolumnowych także piksele w poziomie, tekst
  wyśrodkowany w pionie. Wysokość wiersza bierze się z R9 CRTC (4032: 8 linii, 8032/8096: 9).
- CA2 układu VIA wybiera zestaw znaków (`POKE 59468,14` małe i wielkie litery, `12` wielkie i grafika). Źródło
  rysowało tylko pierwszy zestaw, więc 8032 startował wielkimi literami.
- Jedno przerwanie na ramkę (CB1 PIA1); 2001 działa w 60 Hz, pozostałe w 50 Hz z EDIT ROM-ami 50 Hz.
  KERNAL w obu przypadkach liczy `TI` 60 razy na sekundę.
- Dźwięk to VIA CB2. Rejestr przesuwny taktowany przez T2 liczy `2 × (N+2)` cykli na bit (karta katalogowa 6522).
- Klawiatura graficzna (2001, 4032) i biznesowa (8032, 8096); pozycje klawiszy pochodzą z tabeli EDIT ROM-u.
  PET nie ma klawiszy funkcyjnych, CTRL ani C=, portu joysticka ani złącza kartridży.
- Stacja 8 na IEEE-488 działa na poziomie protokołu i CBM DOS (nie emuluje procesora stacji): D64 (odczyt i zapis),
  D80 (tylko odczyt), PRG jako dyskietka z jednym plikiem (tylko odczyt). Z plików działa `LOAD`/`SAVE` programów i odczyt
  przez kanały; zapis plików SEQ z BASIC-a (`OPEN ...,"X,S,W"`), pliki REL i komendy bezpośrednie bloków nie działają.
  Komendy kanału 15: `I`, `S`, `R`, `V`.
- BASIC 1 (2001-8) nie zapisuje na dyskietkę: po nazwie pliku nie zwalnia ATN i dane idą jako komendy. To zgadza się
  ze znanym błędem IEEE-488 w BASIC 1.0 (stacje wymagały BASIC 2); nie porównywano z prawdziwym sprzętem.
- Poprawione względem źródła przy zapisie: dane `SAVE` nie dopisują się już do nazwy pliku (nazwa lądowała przed
  adresem ładowania), a test dyskowy czyści ekran przed `RUN`, więc może się nie udać.
- Migawka nie obejmuje trwającej transmisji IEEE-488 ani nośników.

## Testy źródłowe

Przeniesione: `PetMachineTests`, `PetCassetteAndUserPortTests`, `PetIeeeBusTests`, `PetD80ImageTests`, `PetCbmDosTests`
(napisane od nowa na wspólny `D64Image`). Testy dyskowe, które w źródle wymagały obrazu z folderu pobranych autora,
tworzą teraz pusty D64.

Nieprzeniesione: `SuperPetMachineTests` (T08); `ChipDemos/Pet*DemoTests` (T13); `CrtcTests` i `Crtc6545VideoTests`
(dotyczą układu CRTC, który w wpfApp4 jest już nowszą wersją używaną przez CPC); `EmulatorPetTests` i `PetDisplayTests`
(UI wpf-app, zastąpione testami modułu); `PetsciiAsciiAdapterTests` (adapter terminala wpf-app).
