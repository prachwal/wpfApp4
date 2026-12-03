# Lokalny BBS na kablu RS-232

Status: **zaimplementowany i sprawdzony na C64 z prawdziwym KERNAL-em** (komputer czyta baner przez `OPEN2,2,0,CHR$(6)` i `GET#2`). Pozostałe komputery z portem szeregowym (Kaypro, VIC-20, Plus/4, PET) dostają to urządzenie z tej samej listy, ale tam go nie sprawdzano.

## Co to jest

`bbs` to urządzenie szeregowe (`ISerialPeripheral`) obok `terminal`, `loopback`, `modem` i `modem-tcp`: mała tablica ogłoszeń po drugiej stronie kabla. Nie ma gniazd TCP ani polityki hostów, więc działa zawsze i nie łączy się z siecią. Dialog pochodzi z BBS-a z repozytorium `prachwal/c64print` (MIT, ten sam autor), który obsługiwał go przez TCP dla modemu VICE.

Wybór: `emulator_control` `serial_attach` z `peripheralId: "bbs"` albo lista urządzeń w panelu portu RS-232.

## Dialog

BBS **milczy, dopóki komputer nic nie wyśle**. Gdy urządzenie jest podłączane, nikt jeszcze nie słucha na kablu (program terminalowy otwiera port później), więc wcześniejsze powitanie by się zgubiło (pierwsza wersja witała od razu i test na C64 pokazał pusty ekran). Dowolny pierwszy bajt (na przykład RETURN) budzi tablicę i nie jest częścią odpowiedzi.

1. Baner `*** WpfApp4 Local BBS ***`, `Welcome, traveler!` i pytanie `Name: `.
2. Imię (do 24 znaków drukowalnych; puste to `Guest`), potem menu: `1. Leave a message`, `2. Information`, `3. Exit`, `Choice: `.
3. `1` prosi o wiadomość (`Message: `) i odpowiada `Message received: …` (do 240 znaków). **Wiadomości nie są zapisywane.**
4. `2` pokazuje krótki opis, `3` żegna (`Goodbye!`) i wraca do stanu uśpienia do następnego bajtu.
5. Nieznany wybór daje `Please choose 1, 2, or 3.` i menu.

Zasady wejścia: linia kończy się CR, LF lub CR LF (LF po CR nie jest drugą linią); bajty poza 32–126 są odrzucane; linia dłuższa niż 512 bajtów jest ucinana. Wyjście to ASCII z końcami CR LF. BBS **nie odsyła znaków** (nie ma zdalnego echa), więc terminal musi je pokazywać lokalnie (półdupleks), tak jak w c64print.

## Plik na kablu RS-232 (`file`)

`file` to urządzenie szeregowe obok pozostałych (`FileSerialPeripheralFactory`, moduł `SerialDevices`). Bajty, które komputer wysyła, są dopisywane do pliku wyjściowego. Bajty z pliku wejściowego są podawane komputerowi, aż do końca pliku.

Pliki wybiera użytkownik: przyciski „Wybierz...” w panelu portu RS-232 (okno przez `FileDialogs`). Przez MCP: `serial_attach` z `peripheralId: "file"`, potem kliknięcie przycisku `SerialFileOutputChooseButton` lub `SerialFileInputChooseButton` i odpowiedź przez `file_dialog` (`answer`, potem klik w okno). Podłączenie bez plików jest dozwolone; bez pliku wyjściowego bajty są odrzucane.

Zasady:

- Plik wyjściowy jest tylko dopisywany (`FileMode.Append`), nigdy nie jest obcinany ani przepisywany, więc zmiana pliku na zewnątrz nie zostaje nadpisana. Wybór istniejącego pliku nie pokazuje pytania o nadpisanie, bo bajty idą na jego koniec.
- Zapis następuje przy końcu linii (CR lub LF), gdy bufor się zapełni i przy odłączeniu. Błąd zapisu (brak miejsca, usunięty plik) zamyka wyjście; status pokazuje `(write failed)`, a emulacja działa dalej.
- Plik, którego nie da się otworzyć do zapisu (katalog, plik tylko do odczytu), jest odrzucany z komunikatem; poprzedni plik zostaje.
- Plik wejściowy jest czytany od początku, z udostępnianiem do zapisu. Tekst dopisany później też zostanie wysłany. Po końcu pliku wysyłanie się zatrzymuje.

## Połączenia TCP (`modem-tcp`)

`modem-tcp` to jedyne urządzenie, które otwiera połączenia TCP. Numer `host:port` wybiera tylko modem utworzony z dostępem do sieci, a adresy tego komputera i link-local są odrzucane, chyba że `SerialDevices:AllowLocalTargets` jest `true`.

**Zgoda na sieć.** Modem z dostępem do sieci nie wybiera `host:port`, dopóki użytkownik nie zaznaczy w panelu portu RS-232 pola „Zezwól na połączenia sieciowe” (`SerialNetworkConsentCheckBox`). Zgoda startuje na wyłączonej i wraca do wyłączonej przy odłączeniu urządzenia albo przy nowej instancji maszyny. Zgody nie ustawia żadna akcja MCP: `serial_*` tylko ją odczytują, jako `serial.networkConsent` (true/false, a `null` przy urządzeniu bez tego przełącznika). Gdy zgody brak, ATDT (z panelu, z programu w emulatorze albo z `serial_send`) dostaje `NO CARRIER`, nie otwiera gniazda i ustawia powód w panelu („Nie wybrano numeru: połączenia sieciowe są niedozwolone…”). Wyłączenie zgody w trakcie połączenia je przerywa. Reguła `SerialDevices:AllowLocalTargets` działa nadal, ponad zgodą.

## Ograniczenia

- ASCII, nie PETSCII: na C64 małe litery z baneru wyświetlają się w trybie wielkich liter jako grafika PETSCII. Program terminalowy z tłumaczeniem ASCII–PETSCII (na przykład CCGMS) pokaże tekst poprawnie. Nie sprawdzono tego z CCGMS.
- Brak linii sterujących: urządzenie trzyma CTS, DSR i DCD aktywne, jak inne proste urządzenia.
- Modem nie wybiera tej tablicy po numerze. Numer 100 pozostaje wewnętrzną usługą echa.
- Nie ma serwera: z zewnątrz nie da się połączyć z tą tablicą. Do połączenia z prawdziwą usługą TCP służy `modem-tcp` (blokuje komputer lokalny, o ile `SerialDevices:AllowLocalTargets` nie jest `true`).
