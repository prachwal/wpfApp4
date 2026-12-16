# Apple II

**ID:** `apple2`  
**Model:** `apple2-48k`  
**Stan:** częściowa implementacja Apple II 48 KiB.

## Zakres

Moduł WPF udostępnia profil `apple2-48k`, debugger, zapis stanu oraz tekstowy ekran diagnostyczny, gdy nie ma lokalnego firmware. Rdzeń ma MOS 6502 taktowany 1 022 727 Hz, 48 KiB RAM, lokalny scalony ROM 8 KiB mapowany pod `$E000–$FFFF`, zatrzask klawiatury oraz przełączniki obrazu i głośnika. Własny ROM należy umieścić w `roms/apple2/apple2.rom`. Opcjonalny ROM znaków 2 KiB w `roms/apple2/character.rom` służy do renderowania glifów Apple II. Pliki ROM nie są dostarczane w repozytorium.

`Apple2ExpansionBus` udostępnia osiem slotów. Sloty 1–7 mają osobne okna ROM `$C100–$C7FF`. Aktywna karta z firmware może przejąć wspólne okno `$C800–$CFFF`, a odczyt lub zapis `$CFFF` zwalnia zaznaczenie. Rejestry slotów są pod `$C080–$C0FF`. Karty implementują `IApple2ExpansionCard` i można je wkładać oraz wysuwać przez `Insert`/`Remove`.

Opcjonalna `Apple2LanguageCard` udostępnia 16 KiB RAM z dwoma bankami `$D000–$DFFF` i wspólnym obszarem `$E000–$FFFF`. Nie zawiera ROM-u Autostart.

## Sprawdzone

- [x] Wektor resetu z lokalnego ROM-u
- [x] Odczyt pamięci debuggera bez skutków ubocznych dla klawiatury
- [x] Izolacja okien slotów i wybór wspólnego ROM-u `$C800`
- [x] Zwolnienie wspólnego okna przez `$CFFF`
- [x] Ochrona zapisu i przełączanie banków Language Card
- [x] Uruchomienie Integer BASIC przez `Ctrl+B`, `Return` z promptu monitora

## Luki

- Widok renderuje tryb tekstowy; renderery lo-res i hi-res oraz wyjście audio pozostają do dodania.
- Przy użyciu oryginalnego monitora reset zatrzymuje się na `*`; `Ctrl+B`, `Return` uruchamia Integer BASIC z promptem `>`.
- Bez lokalnego firmware uruchamia się autorski prompt diagnostyczny, a nie Integer BASIC ani monitor Apple.
- ROM Apple Programmer's Aid pod `$D000` nie jest obecnie mapowany.
- Brak stacji Disk II, kontrolera kasety, joysticka i katalogu rozszerzeń per kopia maszyny.
- Wymagana weryfikacja z legalnie posiadanym ROM-em oraz obrazem Integer BASIC.

## Źródła projektu

- [Apple II Reference Manual](https://apple2history.org/dl/Apple_II_Redbook.pdf)
- [MAME Apple II memory map](https://github.com/mamedev/mame/blob/master/src/mame/apple/apple2.cpp)
- [Language Card manual](https://www.applelogic.org/files/LANGCARDMAN.pdf)
