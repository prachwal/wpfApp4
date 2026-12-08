# Sinclair QL (`sinclairql`)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opis: [sinclair-ql.md](../../sinclair-ql.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.SinclairQl`. ROM `roms/sinclairql/ql_js.rom` jest lokalnie. Źródła:
Sinclair QL Software Developer's Guide i QDOS/SMS Reference Manual (linki w opisie maszyny).

Q1 i Q2 to **podejrzenia z czytania kodu, niepotwierdzone**. Zacznij od testu z prawdziwym ROM-em; jeśli pokaże, że
obecne zachowanie jest dobre, zapisz to i przejdź dalej bez zmian.

## Q1. Protokół IPC zgodny z QDOS

**Podejrzenie:** QDOS wysyła do `$18003` jeden **bit** na zapis (bajt `$0C` dla zera, `$0E` dla jedynki, komenda to
4 bity, najstarszy pierwszy), a odpowiedź czyta z `$18020`: bit 6 = zajęty, bit 7 = dana. `QlIpcHle.WriteNibble`
traktuje cały bajt jako komendę, więc prawdziwy ROM może nie widzieć klawiatury.

**Pliki:** `QlIpcHle.cs`, `Zx8302Peripheral.cs`, testy `QlIpcHleTests.cs`, nowy `SinclairQlRomTests.cs`.

- [ ] Test z ROM-em (pomijany bez pliku): uruchom do ekranu wyboru F1/F2, zbierz zapisy do `$18003`, zapisz je
  w raporcie. To rozstrzyga protokół.
- [ ] **[ZE ŹRÓDŁA]** tabela komend: numer, liczba bitów parametrów, długość odpowiedzi.
- [ ] Testy jednostkowe: komenda 1 (status), 8 (odczyt klawiatury), 9 (wiersz matrycy z 4-bitowym numerem), nadane
  bit po bicie.
- [ ] Test z ROM-em: F1 przechodzi do SuperBASIC, wpisane `PRINT 2+2` pokazuje 4 (porównaj obraz).

**Odbiór:** przez MCP uruchom QL, naciśnij F1, `send_text`, zrzut ekranu.

## Q2. Przerwania ZX8302

**Podejrzenie:** wszystkie źródła zgłaszają poziom 2; potwierdzenie przerwania niczego nie kasuje; program kasuje
źródło zapisem jedynki do bitu 0–4 w `$18021`. Dziś zapis ustawia tylko maski, a potwierdzenie kasuje bity.

**Pliki:** `Zx8302Peripheral.cs`.

- [ ] **[ZE ŹRÓDŁA]** znaczenie bitów 0–7 przy zapisie i odczycie, w tym biegunowość masek 5–7.
- [ ] Testy: źródło stoi do czasu zapisu; zapis jednego bitu nie gasi innych; maska wstrzymuje przerwanie.
- [ ] Test z ROM-em z Q1 nadal przechodzi, migający kursor działa (przerwanie 50 Hz).

## Q3. Microdrive

**Pliki:** `Zx8302Peripheral.cs`, `QlMicrodriveImage.cs`, `QlMicrodriveTests.cs`.

**Fakty:** obraz QLAY to 255 sektorów po 686 bajtów (174930). Zapis do `$18020`: bit 0 dana wyboru napędu, bit 1 zegar
łańcucha wyboru, bit 2 zapis, bit 3 kasowanie. Dziś bit 0 jest numerem napędu.

- [ ] **[ZE ŹRÓDŁA]** układ rekordu QLAY (preambuły, nagłówek, blok, sumy) i kolejność odczytu przez `$18022`/`$18023`.
- [ ] Testy: wybór `mdv1_` i `mdv2_` przez łańcuch; przerwa (gap) między rekordami; odczyt i zapis sektora przez
  rejestry; zła suma nie psuje obrazu.
- [ ] Test z ROM-em i obrazem zbudowanym w teście: `DIR mdv1_` pokazuje nazwę nośnika.
- [ ] Ochrona plików bez zmian (`MediaFileVersion`, `.conflict-*`).

**Odbiór:** `emulator_media microdrive_new`, potem `FORMAT`, `SAVE`, `DIR` w SuperBASIC, wysunięcie i ponowne włożenie.

## Q4. Dźwięk IPC

**Pliki:** nowy `QlSound.cs`, `QlIpcHle.cs`, maszyna, moduł.

Komenda 10 uruchamia dźwięk, 11 go zatrzymuje. **[ZE ŹRÓDŁA]** parametry komendy 10 (dwie wysokości, czas, krok,
zawijanie, losowość, rozmycie) i wzór na częstotliwość.

- [ ] Testy: częstotliwość tonu liczona z próbek; czas trwania; komenda 11 daje ciszę; migawka.
- [ ] `IAudioStreamSource`, ustawienia dźwięku, WAV, MCP.

**Odbiór:** `BEEP 20000,10` w SuperBASIC słychać i widać w WAV.

## Q5. Klawiatura i joysticki

Pełna matryca 8×8 (kursory, Shift, Ctrl, Alt, F1–F5, znaki przestankowe) oraz porty CTL1/CTL2, które w QL są wpięte w
matrycę klawiatury. **[ZE ŹRÓDŁA]** tabela matrycy.

- [ ] Test na każdy klawisz hosta → wiersz i bit; dwa klawisze naraz; `set_joystick`.

## Q6. Porty SER1 i SER2

Nadawanie przez ZX8302 (`$18002` wybiera prędkość i tryb, dane przez `$18022`), odbiór przez IPC. Połączenie ze
wspólnym panelem szeregowym jak w A2 z [01-amiga.md](01-amiga.md). **[ZE ŹRÓDŁA]** rejestry i komendy odbioru.

- [ ] Testy: pętla zwrotna na obu portach, prędkości, migawka. **Odbiór:** `OPEN #3,ser1` z urządzeniem `terminal`.

Poza zakresem: QNET, Gold Card, 8-bitowa szyna 68008 i spowalnianie przez ZX8301 (opisane jako ograniczenie).
