# Apple II

**ID:** `apple2`  
**Modele:** `apple2-48k`, `apple2-plus`  
**Stan:** implementacja Apple II 48 KiB oraz Apple II Plus 48 KiB (z 12 KiB ROM-em `$D000–$FFFF`, gdy dostępny jest `apple2plus.rom`).

Wybrany profil jest zapisywany w `UserSettings.MachineProfiles` pod kluczem `apple2` i przywracany przy otwarciu maszyny. Profile poszczególnych kopii przywraca `MachineInstances`. Zachowanie sprawdza `Apple2ViewModelTests.SelectedProfile_IsPersistedAndRestored`.

## Wersja sprzętu

Profil odpowiada pierwszemu Apple II z 48 KiB RAM, Integer BASIC i starym monitorem z ROM-ów 341-0001–341-0004. To nie jest Apple II Plus ani IIe. Emulacja nie odróżnia jeszcze rewizji płyty głównej. Dostarczony przez użytkownika ROM znaków 341-0036 jest wersją Apple II Plus, więc zestaw procesora i ROM-u systemowego odpowiada oryginalnemu Apple II, a font pochodzi z II Plus.

## Zakres

Moduł WPF udostępnia profil `apple2-48k`, debugger, zapis stanu oraz tekstowy ekran diagnostyczny, gdy nie ma lokalnego firmware. Rdzeń ma MOS 6502 taktowany 1 022 727 Hz, 48 KiB RAM, wybieralny ROM 8 KiB mapowany pod `$E000–$FFFF`, zatrzask klawiatury oraz przełączniki obrazu i głośnika. Firmware można wskazać jako ROM 8 KiB albo złożyć z czterech lokalnych stron po 2 KiB (`$E000`, `$E800`, `$F000`, `$F800`), przełączyć na diagnostyczny i sprawdzić nazwę aktywnego obrazu. Ścieżki są zapisywane osobno dla każdej kopii maszyny, a pliki ROM pozostają poza repozytorium. Opcjonalny Programmer's Aid #1 ROM 2 KiB mapuje się pod `$D000–$D7FF`; aktywny odczyt RAM Language Card ma pierwszeństwo. Tekst renderuje się w stałej ramce 280×192 piksele z glifami 7×8, również gdy nie ma opcjonalnego ROM-u znaków. Game I/O udostępnia cztery wejścia paddle z pomiarem czasowym (około 11 cykli CPU na jednostkę), trzy przyciski aktywne stanem wysokim, lustrzane adresy rejestrów i cztery soft-switch annunciatorów. Profil kontrolera „Paddle” w ustawieniach mapuje osie X/Y na paddle 0/1 i przycisk Fire na PB0. Głośnik przełącza się przez `$C030–$C03F`; cykle CPU są odwzorowywane na 44,1 kHz mono PCM, odtwarzane przez wspólny WinMM z ustawieniami głośności i wyciszenia oraz dostępne dla nagrywania WAV maszyny. Magnetofon odtwarza istniejące WAV i nagrywa do nowych lub istniejących plików WAV; sygnał wejściowy trafia do `$C060/$C068`, a wyjście `$C020–$C02F` jest próbkowane do WAV 8-bit mono 22 050 Hz. Programy można wczytywać poleceniem `LOAD` i zapisywać `SAVE` z Integer BASIC. Opcjonalny ROM znaków 2 KiB w `roms/apple2/character.rom` służy do renderowania glifów Apple II.

MCP `machine_firmware` zwraca `cardFirmware` ze stanem lokalnych ROM-ów SSC i Silentype. Akcje `card_select_rom` oraz `card_clear_rom` ustawiają albo usuwają ścieżkę per kopia maszyny. `emulator_control` zwraca listę `expansions`, status drukarki i dane portu `serial`; `printer_raw` udostępnia przechwycone bajty jako Base64. Karty Silentype nie emulują wyjścia drukarki, więc ich bajty nie trafiają do `printer_raw`.

`Apple2ExpansionBus` udostępnia osiem slotów. Sloty 1–7 mają osobne okna ROM `$C100–$C7FF`. Aktywna karta z firmware może przejąć wspólne okno `$C800–$CFFF`, a odczyt lub zapis `$CFFF` zwalnia zaznaczenie. Rejestry slotów są pod `$C080–$C0FF`. Karty implementują `IApple2ExpansionCard` i można je wkładać oraz wysuwać przez `Insert`/`Remove`.

Opcjonalna karta Apple Silentype jest osobną kartą w slocie 1. Przyjmuje lokalny ROM `341-0039-00` o rozmiarze 2 KiB, mapuje stronę `$C100` oraz wspólne okno `$C800–$CFFF` i respektuje zwalnianie przez `$CFFF`. Lokalna ścieżka firmware jest zapamiętywana per kopia maszyny. Manual Silentype zaleca slot 1, potwierdza ROM C800 i ostrzega o konflikcie, gdy inna karta z ROM-em C800 znajduje się w niższym, sąsiednim slocie. Karta SSC w slocie 2 może być wybrana kolejno przez odczyt własnej strony slotu. Nie emulujemy protokołu sygnałowego dedykowanego złącza, bufora firmware ani mechanizmu termicznego, więc wybór ROM-u nie daje jeszcze wydruku przez hosta. Zgodność guest `PR#1`/`IN#1` pozostaje niezweryfikowana.

Opcjonalna `Apple2LanguageCard` udostępnia 16 KiB RAM z dwoma bankami `$D000–$DFFF` i wspólnym obszarem `$E000–$FFFF`. Nie zawiera ROM-u Autostart.

## Sprawdzone

- [x] Wektor resetu z lokalnego ROM-u
- [x] Odczyt pamięci debuggera bez skutków ubocznych dla klawiatury
- [x] Izolacja okien slotów i wybór wspólnego ROM-u `$C800`
- [x] Zwolnienie wspólnego okna przez `$CFFF`
- [x] Ochrona zapisu i przełączanie banków Language Card
- [x] Uruchomienie Integer BASIC przez `Ctrl+B`, `Return` z promptu monitora
- [x] Odczyt obu polaryzacji WAV przez rejestry `$C060/$C068` po uruchomieniu `LOAD`
- [x] Nagrywanie wyjścia kasety przez `$C020` do WAV i ponowny odczyt nagranego sygnału
- [x] Ton z cyklowego dostępu CPU do `$C030`, WAV 44,1 kHz bez konsumenta WinMM, klik z wygaszeniem, mute oraz reset/pauza/restore audio
- [x] Wybór diagnostycznego lub lokalnego firmware, import czterech stron 2 KiB, trwałość per kopia i Programmer's Aid pod `$D000` z priorytetem Language Card
- [x] MCP Release: `machine_firmware` widoczne w `tools/list`, komplet stron ROM oraz lokalny Programmer's Aid pod `$D000`; uruchomienie monitora i promptu Integer BASIC `>` przez `Ctrl+B`, Return
- [x] Karta Disk II 16 sektorów w slocie 6, P5/P6 walidowane jako dokładna para oraz dwa napędy z fazami, silnikiem i sekwencerem P6
- [x] Obrazy 140 KiB `.do`/`.po`, dekoder/enkoder ścieżek 6-and-2, zapis zwrotny z kopią `.bak` i ochrona konfliktu zewnętrznej zmiany pliku
- [x] Osobny profil 13-sektorowy dla pary P5/P6 341-0009/0010, 35 × 13 sektorów, `.d13` 116 480 B w kolejności DOS i osobny kodek 5-and-3; testy Release używają syntetycznego obrazu
- [ ] MCP z lokalną parą PROM 341-0009/0010 i napędem `.d13` wymaga sprawdzenia po uruchomieniu aktualnego builda
- [x] Stan maszyny zachowuje kartę i oba obrazy napędów; test Release przywraca ścieżkę i ochronę zapisu
- [x] MCP Debug: lokalne PROM-y 341-0027/0028 zgłosiły poprawną zainstalowaną parę; tymczasowa kopia maszyny przyjęła, pokazała w statusie i wysunęła testowy obraz `.do`
- [x] Karta drukarki równoległej w slocie 1, latch `$C090`, wymuszony STROBE `$C092`, hostowy FX-80, zapis surowych bajtów i eksport stron; PR#1 pozostaje niedostępne bez lokalnego PROM-u 341-0019
- [x] Super Serial Card w slocie 2, 6551 pod `$C0A8–$C0AB`, baud/framing oraz wspólny hostowy port serial; opcjonalny lokalny ROM 2 KiB mapuje `$C800–$CFFF` i jest zwalniany przez `$CFFF`
- [x] Osobna karta Silentype w slocie 1, lokalny ROM 2 KiB oraz wspólne C800 z SSC slot 2; brak przechwytywania protokołu drukarki i modelu mechaniki
- [x] Warunkowe testy uruchamiają kod z syntetycznego sektora przez rzeczywiste PROM-y Disk II 13- i 16-sektorowe. Pełny rozruch DOS i guest `SAVE`/`LOAD` pozostają niezweryfikowane.
- [x] Warunkowe testy Apple II Plus sprawdzają `PR#1` z PROM-em Parallel Printer i `IN#2` z ROM-em SSC oraz jawną konfiguracją ACIA. Automatyczna inicjalizacja SSC pozostaje niezweryfikowana.

## Luki

- Widok renderuje tekst 40×24, lo-res 40×48 w 16 kolorach oraz hi-res 280×192 z obu stron pamięci. Hi-res odwzorowuje sześć uproszczonych barw artefaktowych na podstawie fazy kolumny, D7 i sąsiednich pikseli, również przez granice bajtów. Mixed mode pokazuje grafikę w liniach 0–159 i tekst ze wskazanej strony w liniach 160–191. To nie jest cyklowy przebieg kompozytowy NTSC.
- Przy użyciu oryginalnego monitora reset zatrzymuje się na `*`; `Ctrl+B`, `Return` uruchamia Integer BASIC z promptem `>`.
- Bez lokalnego firmware uruchamia się autorski prompt diagnostyczny, a nie Integer BASIC ani monitor Apple.

## Peryferia do kompletnego zestawu z epoki

| Priorytet | Urządzenie | Rola historyczna | Stan |
|---|---|---|---|
| Wbudowane | Game I/O i dwa kontrolery paddle | Odczyt analogowych osi przez port gry; typowe gry korzystały z paddli, joystick może je zastąpić | Zaimplementowano cztery rejestry paddle, przyciski, annunciatory i dwa kontrolerowe osie; timer odczytuje zegar CPU na granicach instrukcji |
| Wbudowane | Interfejs magnetofonu kasetowego | Wczytywanie i zapis programów przez złącza kasety na płycie | Odczyt i nagrywanie WAV przez `$C060/$C068` oraz `$C020–$C02F` |
| Wbudowane | Głośnik | Generowanie dźwięku przez przełącznik `$C030` | Cykle CPU mapowane na 44,1 kHz mono PCM, wspólny WinMM i nagrywanie WAV maszyny |
| Wbudowane | Wyjście kompozytowe NTSC | Obraz tekstowy i grafika lo-res/hi-res w kolorze | Tekst, lo-res, hi-res z sześcioma kolorami artefaktowymi i mixed mode; bez cyklowego przebiegu composite |
| Karta, zwykle slot 6 | Disk II i dwa napędy 5,25 cala | Odczyt i zapis obrazów 16-sektorowych oraz starszych 13-sektorowych; uruchamianie systemu wymaga obrazu DOS | Para PROM 341-0027/0028 obsługuje `.do`/`.dsk` DOS order i `.po` ProDOS order, dokładnie 140 KiB, z kodowaniem 6-and-2. Para PROM 341-0009/0010 obsługuje `.d13` DOS 3.2 raw order, dokładnie 116 480 B, z osobnym kodowaniem 5-and-3 i geometrią 35 × 13. Nie deklarujemy `.nib` ani WOZ |
| Karta, slot 0 | Language Card 16 KiB | Rozszerzenie pamięci dla programów wymagających dodatkowego RAM | Jest zaimplementowana jako opcjonalna karta |
| Karta, slot 1 | Apple Parallel Printer card | Centronics oraz ogólne 8-bitowe wyjście równoległe | FX-80 i zapis wydruku są dostępne przez latch `$C090` oraz STROBE `$C092`. PROM 341-0019 nie jest dołączony, więc ROM karty i `PR#1` nie działają bez lokalnego firmware. |
| Karta, slot 2 | Apple Super Serial Card | Modem i komunikacja z terminalem | Rejestry 6551, IRQ procesora i port serial dostępne po włożeniu karty; ROM 341-0065 można wskazać lokalnie. Warunkowy test `IN#2` na Apple II Plus używa lokalnego ROM-u i jawnej konfiguracji ACIA. Automatyczna inicjalizacja pozostaje niezweryfikowana. |
| Karta, slot 1 | Apple Silentype interface | Dedykowany synchroniczny interfejs do drukarki termicznej Silentype | Osobny slot 1 i lokalny 2 KiB ROM `341-0039-00` mapowany przez wspólną szynę C800. Manual potwierdza inicjalizację `PR#1` i `IN#1`, lecz emulator nie odtwarza sygnałów dedykowanego kabla ani mechaniki i nie tworzy hostowego wydruku. |
| Opcjonalne | Apple Programmer's Aid #1, ROM `$D000` | Dodatkowe narzędzia programistyczne, nie wymagane do Integer BASIC ani DOS | Obsługiwany jest lokalny ROM 2 KiB z pierwszeństwem aktywnego RAM Language Card |

Pierwszy Apple II miał kasetę i port Game I/O jako elementy płyty głównej, a nie karty rozszerzeń. Dwa paddle były częścią standardowego wyposażenia. Disk II dodaje się jako kartę i napęd, gdy celem jest późniejszy, dyskietkowy zestaw Apple II z epoki. Źródła podają te elementy w specyfikacji modelu z 1977 roku oraz instrukcji Apple II ([specyfikacja z 1977](https://archive.computerhistory.org/resources/text/Apple/Apple.II.1977.102637933.pdf#page=4), [instrukcja Apple II](https://apple2history.org/dl/Apple_II_Redbook.pdf)).

## Źródła projektu

- [Apple II Reference Manual](https://apple2history.org/dl/Apple_II_Redbook.pdf)
- [MAME Apple II memory map](https://github.com/mamedev/mame/blob/master/src/mame/apple/apple2.cpp)
- [Language Card manual](https://www.applelogic.org/files/LANGCARDMAN.pdf)
- [Apple Parallel Printer Interface Card manual](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/hardware/io/a2_parallel_interface_card.pdf)
- [Apple Silentype Operation and Reference Manual](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/hardware/printers/apple_silentype_operation_and_reference_manual.pdf)
