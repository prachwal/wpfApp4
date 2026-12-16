# Apple II

**ID:** `apple2`  
**Model:** `apple2-48k`  
**Stan:** częściowa implementacja Apple II 48 KiB.

## Wersja sprzętu

Profil odpowiada pierwszemu Apple II z 48 KiB RAM, Integer BASIC i starym monitorem z ROM-ów 341-0001–341-0004. To nie jest Apple II Plus ani IIe. Emulacja nie odróżnia jeszcze rewizji płyty głównej. Dostarczony przez użytkownika ROM znaków 341-0036 jest wersją Apple II Plus, więc zestaw procesora i ROM-u systemowego odpowiada oryginalnemu Apple II, a font pochodzi z II Plus.

## Zakres

Moduł WPF udostępnia profil `apple2-48k`, debugger, zapis stanu oraz tekstowy ekran diagnostyczny, gdy nie ma lokalnego firmware. Rdzeń ma MOS 6502 taktowany 1 022 727 Hz, 48 KiB RAM, lokalny scalony ROM 8 KiB mapowany pod `$E000–$FFFF`, zatrzask klawiatury oraz przełączniki obrazu i głośnika. Game I/O udostępnia cztery wejścia paddle z pomiarem czasowym (około 11 cykli CPU na jednostkę), trzy przyciski aktywne stanem wysokim, lustrzane adresy rejestrów i cztery soft-switch annunciatorów. Profil kontrolera „Paddle” w ustawieniach mapuje osie X/Y na paddle 0/1 i przycisk Fire na PB0. Magnetofon odtwarza istniejące WAV i nagrywa do nowych lub istniejących plików WAV; sygnał wejściowy trafia do `$C060/$C068`, a wyjście `$C020–$C02F` jest próbkowane do WAV 8-bit mono 22 050 Hz. Programy można wczytywać poleceniem `LOAD` i zapisywać `SAVE` z Integer BASIC. Własny ROM należy umieścić w `roms/apple2/apple2.rom`. Opcjonalny ROM znaków 2 KiB w `roms/apple2/character.rom` służy do renderowania glifów Apple II. Pliki ROM nie są dostarczane w repozytorium.

`Apple2ExpansionBus` udostępnia osiem slotów. Sloty 1–7 mają osobne okna ROM `$C100–$C7FF`. Aktywna karta z firmware może przejąć wspólne okno `$C800–$CFFF`, a odczyt lub zapis `$CFFF` zwalnia zaznaczenie. Rejestry slotów są pod `$C080–$C0FF`. Karty implementują `IApple2ExpansionCard` i można je wkładać oraz wysuwać przez `Insert`/`Remove`.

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

## Luki

- Widok renderuje tryb tekstowy; renderery lo-res i hi-res oraz wyjście audio pozostają do dodania.
- Przy użyciu oryginalnego monitora reset zatrzymuje się na `*`; `Ctrl+B`, `Return` uruchamia Integer BASIC z promptem `>`.
- Bez lokalnego firmware uruchamia się autorski prompt diagnostyczny, a nie Integer BASIC ani monitor Apple.
- ROM Apple Programmer's Aid pod `$D000` nie jest obecnie mapowany.
- Wymagana weryfikacja z legalnie posiadanym ROM-em oraz obrazem Integer BASIC.

## Peryferia do kompletnego zestawu z epoki

| Priorytet | Urządzenie | Rola historyczna | Stan |
|---|---|---|---|
| Wbudowane | Game I/O i dwa kontrolery paddle | Odczyt analogowych osi przez port gry; typowe gry korzystały z paddli, joystick może je zastąpić | Zaimplementowano cztery rejestry paddle, przyciski, annunciatory i dwa kontrolerowe osie; timer odczytuje zegar CPU na granicach instrukcji |
| Wbudowane | Interfejs magnetofonu kasetowego | Wczytywanie i zapis programów przez złącza kasety na płycie | Odczyt i nagrywanie WAV przez `$C060/$C068` oraz `$C020–$C02F` |
| Wbudowane | Głośnik | Generowanie dźwięku przez przełącznik `$C030` | Jest przełącznik, brak wyjścia audio |
| Wbudowane | Wyjście kompozytowe NTSC | Obraz tekstowy i grafika lo-res/hi-res w kolorze | Jest tekst; grafika i sygnał NTSC do dodania |
| Karta, zwykle slot 6 | Disk II i napęd 5,25 cala | Uruchamianie DOS i programów z dyskietek; popularny późniejszy zestaw z epoki | Brak kontrolera i napędu. Do wiernego startu z DOS potrzebny jest ROM kontrolera Disk II 256 B, którego nie ma w przekazanym zestawie |
| Karta, slot 0 | Language Card 16 KiB | Rozszerzenie pamięci dla programów wymagających dodatkowego RAM | Jest zaimplementowana jako opcjonalna karta |
| Opcjonalne | Karta drukarki równoległej lub karta szeregowa | Drukarka, modem i komunikacja z terminalem | Brak kart i hostowych urządzeń |
| Opcjonalne | Apple Programmer's Aid #1, ROM `$D000` | Dodatkowe narzędzia programistyczne, nie wymagane do Integer BASIC ani DOS | ROM został dostarczony, ale nie jest mapowany |

Pierwszy Apple II miał kasetę i port Game I/O jako elementy płyty głównej, a nie karty rozszerzeń. Dwa paddle były częścią standardowego wyposażenia. Disk II dodaje się jako kartę i napęd, gdy celem jest późniejszy, dyskietkowy zestaw Apple II z epoki. Źródła podają te elementy w specyfikacji modelu z 1977 roku oraz instrukcji Apple II ([specyfikacja z 1977](https://archive.computerhistory.org/resources/text/Apple/Apple.II.1977.102637933.pdf#page=4), [instrukcja Apple II](https://apple2history.org/dl/Apple_II_Redbook.pdf)).

## Źródła projektu

- [Apple II Reference Manual](https://apple2history.org/dl/Apple_II_Redbook.pdf)
- [MAME Apple II memory map](https://github.com/mamedev/mame/blob/master/src/mame/apple/apple2.cpp)
- [Language Card manual](https://www.applelogic.org/files/LANGCARDMAN.pdf)
