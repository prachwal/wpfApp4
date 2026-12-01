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

## Ograniczenia

- ASCII, nie PETSCII: na C64 małe litery z baneru wyświetlają się w trybie wielkich liter jako grafika PETSCII. Program terminalowy z tłumaczeniem ASCII–PETSCII (na przykład CCGMS) pokaże tekst poprawnie. Nie sprawdzono tego z CCGMS.
- Brak linii sterujących: urządzenie trzyma CTS, DSR i DCD aktywne, jak inne proste urządzenia.
- Modem nie wybiera tej tablicy po numerze. Numer 100 pozostaje wewnętrzną usługą echa.
- Nie ma serwera: z zewnątrz nie da się połączyć z tą tablicą. Do połączenia z prawdziwą usługą TCP służy `modem-tcp` (blokuje komputer lokalny, o ile `SerialDevices:AllowLocalTargets` nie jest `true`).
