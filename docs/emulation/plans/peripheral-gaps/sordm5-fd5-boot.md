# Sord M5 — odbiór rozruchu FD-5

## Stan

Porównano mapę portów i sygnały PPI z MAME. Test lokalny potwierdza wymianę bajtów w obu kierunkach w trybie 2. Lokalny ROM FD-5 uruchamia CPU napędu i potwierdza odbiór bajtu PI-5. Rozruch systemu dyskowego pozostaje niezweryfikowany.

[Katalog MAME](https://data.spludlow.co.uk/mame/machine/m5) identyfikuje `sordfd5.rom` jako 16384 B, CRC32 `7263BBC5`, SHA-1 `B729500D3D2B2E807D384D44B76EA5AD23996F4A`. [Indeks archiwum](https://www.planetemu.net/en/rom/mame-roms-merged/m5) wymienia ten plik. Licencja na redystrybucję obrazu pozostaje niepotwierdzona. `scripts/rom-readiness.py` sprawdza CRC lokalnego `fd5.rom`.

Test z diagnostycznym kodem Z80 na płycie FD-5 sprawdza odczyt i zapis sektora dla obrazów 160 i 320 KiB oraz odtworzenie stanu podczas odczytu.

Obrazy 320 KiB przechowują głowice kolejno w obrębie cylindra, zgodnie z [formatem MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/upd765_dsk.cpp). Test sprawdza odczyt obu głowic i pozycję zapisu na kolejnym cylindrze.

`python scripts/check-sord-fd5-mcp.py` oraz wariant `--phase write` sprawdzają przez MCP odtworzenie podczas odczytu i zapisu sektora na drugiej głowicy. Skrypt ponownie montuje zapisany obraz. Test używa diagnostycznego ROM-u FD-5. Po odtworzeniu zapis może trafić do kopii konfliktowej wskazanej w stanie napędu.

## Zakres

FD-5 ma osobny Z80, µPD765, PPI 8255 i ROM; 160/320 KiB. Porty CPU FD-5 0x00/01 FDC, 0x40 silnik, 0x50 TC.

Schemat pokazuje dekodowanie A4–A7 przez 74LS138. Pozostałe bity niskiego bajtu są ignorowane poza A0 wybierającym rejestr FDC. Test obejmuje adresy lustrzane i nieaktywną połowę przestrzeni portów.

Na schemacie dwa układy 6116 mają wspólne linie A0–A10 i osobne wybory z dekodera A14–A15. RAM zajmuje 8000h–BFFFh i C000h–FFFFh, z odbiciami co 2 KiB. Obszar 4000h–7FFFh pozostaje niewybrany. Odtwarzanie starszych stanów 48 KiB zachowuje dane spod 8000h i C000h. MAME używa uproszczonej mapy 4000h–FFFFh.

## Pliki i implementacja

Obszar zmian: SordFd5.cs; SordFd5DiskImage.cs.

MAME `fd5_data_r/w` wystawia impulsy ACK na PC6 i STB na PC4. `ppi_pc_r` przestawia bity danych komunikacyjnych FD-5. MAME sygnalizuje obejście ROM i niedokończoną emulację FD-5.

- [x] Porównać `SordFd5.HostRead`, `HostWrite`, `ReadStatus` i `In/Out` z mapą bitów MAME; zweryfikować NMI i polaryzację STB/ACK.
- [x] Uruchomić oryginalny firmware FD-5 i sprawdzić potwierdzenie bajtu hosta w `SordFd5RomTests`.
- [x] Potwierdzić wykonanie oryginalnego firmware napędu w aplikacji przez `scripts/check-local-peripheral-roms-mcp.py`.
- [ ] Z lokalnym `fd5.rom` prześledzić reset, komunikację PPI oraz komendy µPD765. Skorygować tylko rozbieżności potwierdzone śladem.
- [ ] Rozruch 160 i 320 KiB, odczyt katalogu i pliku; zapis sektora, zapis obrazu i ponowny odczyt. W MCP sprawdzić też restore podczas transferu.

## Odbiór

- [ ] Rozruch i odczyt katalogu, zapis pliku oraz ponowne zamontowanie obrazu; zapisać wyniki MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Przerysowany schemat FD-5](https://dlabi.cz/data/imgs/schemata/PCB-schema-FD-5-A2-Zeravsky.png)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)

