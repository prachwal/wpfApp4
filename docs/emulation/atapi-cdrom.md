# ATAPI CD-ROM (Generic PC 386)

Napęd CD-ROM ATAPI na drugim kanale IDE (master): porty 170h-177h i 376h, IRQ 15, transfer tylko PIO. Kod: `AtapiCdController` (`WpfApp4.Emu.Devices.Pc`), obraz: `IsoImage` (`WpfApp4.Emu.Media.Pc`, interfejs `IOpticalImage` w `Emu.Abstractions`), wpięcie: `AtBus.CdController` (parametr `cdRom`), `Pc386Hardware.CdRom`.

## Kiedy napęd jest w maszynie

Tylko Generic PC 386 i tylko gdy konfiguracja ma `cdrom-image` na złączu `cd0` karty `fdc-hdc-at` (preset `generic-pc-386` ma; profil podstawowy `pc386-vga` nie ma). Dodanie napędu przez MCP: `machine_configure` `attach` (`cd0`, `cdrom-image`), potem `apply` (jedyny reset; bez niego pracująca maszyna zostaje z napędami, z którymi ją zbudowano, a `cdrom_insert` zwraca `success: false`). Inne płyty z `cd0` nadal odrzucają start luką `cdrom`.

Wyłączony napęd nic nie kosztuje: `AtBus.CdController` jest `null`, porty 170h-177h/376h czytają się jak dotąd (FFh), a w `In`/`Out`/`Advance` dochodzi jedno porównanie z `null` (pomiar w t16-pc386.md, etap 3).

## Źródła

- SFF-8020i, *ATA Packet Interface for CD-ROMs* rev. 2.6: protokół pakietowy (2.6, rejestr przyczyny przerwania, tabela 17), zestaw poleceń (rozdz. 6), dane czułości i UNIT ATTENTION (rozdz. 4), START STOP UNIT i PREVENT/ALLOW (6.30, 6.13), READ TOC (6.23), MODE SENSE (6.17).
- ATA/ATAPI-4 (T13/1153D): rejestry, sygnatura ATAPI 14h/EBh, SRST (9.2), diagnostyka (9.12), IDENTIFY DEVICE odrzucane przez ATAPI (8.12), IDENTIFY PACKET DEVICE, DEVICE RESET.
- MMC-2 (SFF-8090): READ TOC format 1 (sesje), strona trybu 2Ah (zdolności).
- SPC-2: REQUEST SENSE (czyta i kasuje UNIT ATTENTION), INQUIRY (nie jest blokowane przez UNIT ATTENTION).
- ECMA-130 (Yellow Book): układ surowego sektora 2352 B (sync 12 B, nagłówek 4 B, MODE 1: dane od bajtu 16, MODE 2 forma 1: podnagłówek 8 B, dane od 24).

## Osobliwości, które odtwarza (każda ma test w `AtapiCdControllerTests`)

- SRST: BSY od razu po ustawieniu bitu, po zwolnieniu sygnatura 14h/EBh, kod błędu 01h, DRDY wyczyszczone (ATAPI).
- IDENTIFY DEVICE (ECh): przerwane (ABRT) z sygnaturą ATAPI w rejestrach; tak sterowniki odróżniają ATAPI od ATA i próbują A1h.
- PACKET z bitem DMA w rejestrze cech: ABRT (DMA nie jest zrobione).
- DRQ pakietu bez przerwania (IDENTIFY PACKET: słowo 0 = 8580h, typ DRQ 0); przerwanie przy każdym bloku danych (do limitu bajtów z cylindrów, nieparzysty zaokrąglany w dół, 0 = największy parzysty) i jedno przy statusie końcowym.
- Po zmianie płyty pierwsze polecenie (poza INQUIRY i REQUEST SENSE) kończy się CHECK CONDITION: UNIT ATTENTION 28h (jest płyta) albo NOT READY 3Ah (nie ma); REQUEST SENSE bez zapamiętanego błędu zwraca oczekujący UNIT ATTENTION i go kasuje. Wysunięcie przez gościa nie ustawia UNIT ATTENTION (gość wie), tylko NOT READY 3Ah.
- Klucz czułości w bitach 7-4 rejestru błędów przy CHECK CONDITION; długość alokacji obcina odpowiedź.
- READ(10/12) poza płytą: ILLEGAL REQUEST 21h; zero bloków nie jest błędem. READ TOC: format 0 (ścieżka 1 i lead-out AAh, LBA lub MSF z 150 ramkami przerwy), format 1 (sesje; format także w bitach 7-6 bajtu 9 jak w SFF-8020i), nieznana ścieżka lub format 2: INVALID FIELD IN CDB (24h).
- PREVENT MEDIUM REMOVAL blokuje START STOP UNIT z LoEj (ILLEGAL REQUEST 53h/02h, MEDIA REMOVAL PREVENTED); ALLOW lub reset zwalnia. Wysunięcie przez gościa wyjmuje płytę (zdarzenie `MediaEjectedByGuest`). Wymiana z MCP lub panelu zawsze działa (jak szpilka w napędzie).
- MODE SENSE(10): typ nośnika 01h (płyta danych 120 mm) albo 70h (zamknięte, brak płyty), strona 2Ah bez audio; inne strony i wartości zapisane: INVALID FIELD / SAVING PARAMETERS NOT SUPPORTED. MODE SELECT(10) przyjmuje i ignoruje listę parametrów (faza danych do urządzenia).
- nIEN (rejestr sterowania, bit 1) maskuje przerwanie, status zostaje; urządzenie 1 na kanale nie odpowiada (odczyt 0).

## Czego nie ma

DMA, audio CD i READ CD, GET CONFIGURATION i GET EVENT STATUS (ILLEGAL REQUEST 20h), płyty wielosesyjne i wiele ścieżek (obraz to jedna ścieżka danych), MODE 2 forma 2 (2324 B), opóźnienia (polecenie kończy się od razu, BSY nie jest widoczne między pakietem a statusem), drugi napęd na kanale, zapis stanu z płytą.

## Nośnik

`.iso` (2048 B na blok) albo surowy `.bin` jednej ścieżki (2352 B, MODE 1 lub MODE 2 forma 1, rozpoznany po synchronizacji w pierwszym sektorze). Plik otwierany tylko do odczytu, czytany na żądanie. Obraz jest tylko do odczytu, więc ten sam plik może być w kilku maszynach; slot `cd0` w `MediaLocks` jest zawsze `Writable: false`, a napęd, który ten plik zapisuje (np. dyskietka), nadal dostaje odmowę.

## MCP i panel

`emulator_media`: `cdrom_insert` (`filePath`), `cdrom_eject`; odpowiedź ma `cdRom` (`image`, `hasDisc`, `removalPrevented`, `description`) i `cdRomError`. Kontrakt: `IEmulatorCdRomController` w `EmulatorExtensionContracts.cs`. Panel PC ma kartę „Napęd CD-ROM” (`PcCdRomText`, `PcPickCdRomButton`, `PcEjectCdRomButton`) widoczną tylko z napędem. Nowa kopia 386 z napędem montuje pierwszy `.iso` z `images/generic-pc-386/` (jak dysk C:).

## Testy

`AtapiCdControllerTests` (36 w tym pliku i `IsoImageTests`), `Pc386MachineTests` (napęd na magistrali), `Pc386SessionTests` (wkładanie, wysuwanie, ten sam plik w dwóch maszynach, przebudowa), `McpServerTests` (akcje MCP), oraz test lokalny `Pc386RealBiosTests.BochsBios_ShouldBootAnElToritoCdThroughTheAtapiDrive`: prawdziwy BIOS Bochs wykrywa napęd, czyta katalog El Torito i uruchamia `msdos622.iso` do menu „MS-DOS 6.22 StartUp”. Test jest pomijany bez ROM-u i obrazu (zmienna `WPFAPP_CD_ISO` albo `images/generic-pc-386/msdos622.iso`); obrazy nie trafiają do gita.
