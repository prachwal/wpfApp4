# Acorn Atom

## Cel i zakres

Karta modułu `WpfApp4.Modules.Atom` opisuje obsługiwane profile `atom` i `atom-2k`.

## Stan

Obowiązuje. Zakres kontrolera dyskowego jest częściowy.

## Sprzęt i nośniki

- MOS 6502 pracuje przy 1 MHz. Moduł używa MC6847, PPI 8255 i VIA 6522.
- PPI udostępnia wejście kasety na PC5 i zegar na PC4. Dekoder CUTS odtwarza TAP/ATM, mono PCM WAV 8/16-bit i UEF z danymi 300 baud. UEF obsługuje bloki `0100`, `0110`, `0111`, `0112`, `0113` i `0117`. Nieobsługiwane bloki sygnałowe są odrzucane.
- Zapis kasety rejestruje sygnał PC0/PC1 do mono PCM WAV. Nagranie można zatrzymać i zapisać z panelu kasety. Stan maszyny zachowuje pozycję zapisu i fazę generatora.
- TAP/ATM zawiera 16-bajtową nazwę, 16-bitowy adres ładowania, adres wykonania i długość w kolejności little-endian, a następnie dane. Odtwarzacz tworzy bloki COS do 256 bajtów z nazwą, numerem, adresami i sumą modulo 256. Obsługiwany jest jeden plik w obrazie, z nazwą do 13 znaków.
- Drukarka Centronics korzysta z VIA Port A, CA2 jako strobe i CA1 jako ACK. Wydruk odbiera `PrinterHost`.
- Opcjonalny kontroler 8271 jest podłączany po znalezieniu lokalnego `roms/atom/dos.rom` (4 KB). ROM DOS zajmuje `0xE000–0xEFFF`, a rejestry kontrolera `0x0A00–0x0A7F`. Model obsługuje transfer PIO z NMI, odczyt i zapis sektorów, seek, verify, read ID oraz podstawowe rejestry specjalne.
- Disk Pack udostępnia 2 KB RAM na katalog i bufory DOS (`0x2000–0x27FF`) oraz 1 KB na tekst BASIC (`0x3C00–0x3FFF`). Profil `atom` już mapuje te zakresy, a w profilu `atom-2k` pojawiają się po podłączeniu kontrolera. [Instrukcja Acorn, s. 196](https://theoddys.com/acorn/acorn_system_computers/atom/Atomic%20Theory%20and%20Practice.pdf#page=200), [Atom Disk Pack](https://www.theoddys.com/acorn/acorn_system_computers/atom/atom_disk_pack/atom_disk_pack.html).
- Obrazy SSD mają 40 lub 80 ścieżek, 10 sektorów po 256 bajtów. Zapis jest buforowany do jawnego zapisu obrazu. Stan zawiera pozycję kasety i dane kontrolera w trakcie transferu.

## Ograniczenia

8271 obsługuje formatowanie ścieżki i skanowanie danych. Obraz SSD nie zachowuje fizycznej kolejności sektorów, CRC ani znaczników deleted data. Czasy mechaniczne i odbiór z rzeczywistym ROM DOS wymagają osobnego sprawdzenia. Odtwarzanie WAV i UEF obejmuje tylko wskazane warianty. Wieloplikowe obrazy TAP nie są obsługiwane. Lokalny test ROM sprawdza zapis bloku przez `*SAVE` i odczyt przez `*LOAD` z nagranego WAV.

## MCP

`emulator_media` udostępnia montowanie, wysuwanie i zapis dysku oraz sterowanie kasetą. `emulator_control` obsługuje stan maszyny. Dostępność dysku zależy od lokalnego ROM DOS.

## Źródła

- [Mapa pamięci Atom i rozszerzeń](https://www.vintagecomputer.net/fjkraan/comp/atom/functech.html)
- [The Advanced Disk User Guide, rozdział 3](https://acorn.huininga.nl/pub/docs/manuals/Cambridge%20Microcomputer%20Centre/The%20Advanced%20Disk%20User%20Guide.pdf)
- [Atom Disc Pack](https://chrisacorns.computinghistory.org.uk/Computers/AtomDiscPack.html)
- [Format plików ATM/TAP](https://docs.rs/format198x-acorn-atom-atm/latest/format198x_acorn_atom_atm/)
- [Nagłówki bloków COS](https://github.com/joakimoh/AtomTapeUtils/blob/master/shared/AtomBlockTypes.h) i [suma kontrolna](https://github.com/joakimoh/AtomTapeUtils/blob/master/shared/FileBlock.cpp)
- [Model kontrolera](../../../src/Emulation/WpfApp4.Emu.Machines.Atom/AtomFdc8271.cs) i [testy](../../../tests/Emulation/WpfApp4.Emu.Machines.Atom.Tests/AtomFdc8271Tests.cs)
