# Plan wdrożenia peryferiów nowych maszyn

## Cel i zakres

Na podstawie [specyfikacji](2026-12-20-new-machines-peripherals-design.md) i [analizy plików](2026-12-20-new-machines-peripherals-analysis.md) doprowadzić obsługę uzasadnionych sprzętowo kaset, dysków, drukarek i portów szeregowych do działania przez magistralę, UI i MCP.

## Stan

Aktualizacja 2026-12-20. Wdrożono obsługę potwierdzonych interfejsów oraz testy maszyn, modułów i urządzeń. [Macierz sprzętu i odbioru](2026-12-20-new-machines-peripherals-matrix.md) oraz [karty maszyn](../machines/README.md) opisują zakres i ograniczenia.

Weryfikacja BBC Micro objęła wpisanie `*LOAD TEST 1900`, odtworzenie UEF, porównanie bajtów w RAM i wykonanie programu przez `CALL &1900` za pomocą MCP. Pilot kasety zgłasza przerwanie ACIA, co pozwala MOS rozpoznać bajt synchronizacji. Sprawdzono także pojedyncze naciśnięcia przy 100% i w trybie Unlimited. Na czas fizycznego naciśnięcia BBC pracuje w tempie rzeczywistym. Utrata fokusu zwalnia klawisze.

Kolejna sesja poprawiła odczyt kaset Atom, MTX i Oric oraz mapowanie klawiatury Atom, MTX i Oric. Przez MCP sprawdzono nazwane kasety Atom, MTX i Oric. Testy ROM obejmują również wykonanie programu z kasety w CoCo, Dragon i Oric. Testy CPU odczytują sektory przez kontrolery Atom, BBC, CoCo, Einstein, SVI i MTX. MCP potwierdził odczyt pełnego sektora CoCo w trybach FM i MFM z napędu 1. CoCo i Dragon odtwarzają wybór gęstości z zatrzasku.

SI-5 dla Sord M5 udostępnia 8251 taktowany z CTC. Testy maszyny i modułu przeszły. MCP potwierdził pętlę zwrotną, odbiór z terminala i odtworzenie rozszerzenia ze stanu. ROM terminala SI-5 pozostaje niepotwierdzony.

Programy diagnostyczne uruchomione przez MCP potwierdziły wydruk z Atom, MTX, Einstein, Oric, Sord M5 i Dragon 32. Potwierdzono transmisję w obu kierunkach dla MTX, Einstein, Oric i CoCo. Testy używały tymczasowych ROM-ów diagnostycznych.

Terra zweryfikowała plan i wskazała braki w mapowaniu RAM Atom, zapisie CoCo, odbiorze kaset oraz dokumentacji. Uzupełniono RAM i formatowanie/scan Atom, zapis DSK/VDK CoCo oraz odczyt PCM WAV CreatiVision. MCP potwierdził wykonanie diagnostyki Atom 8271, zapis sektora CoCo i zmianę sygnału kasety CreatiVision w RAM. Obejrzano panel kasety w aplikacji. Rozruch DOS i odczyt oryginalnych programów wymagają zgodnych obrazów ROM i nośników.

Kompilacja projektów objętych zmianami i testy xUnit przeszły. MCP sprawdzono na wszystkich dziewięciu profilach, w tym montowanie nośników i odtwarzanie stanów. Dla kontrolerów bez lokalnych ROM-ów użyto tymczasowych ROM-ów diagnostycznych. Programy diagnostyczne SVI i BBC Micro potwierdziły wydruk oraz dwukierunkową transmisję portu szeregowego. Sprawdzenie rozruchu z rzeczywistych dysków i brakujących ROM-ów pozostaje otwarte.

Pomiar Release na pętli Z80 przez 120 klatek dał dla SVI 123,133 ms wobec 123,248 ms bazowo, a dla Sord M5 94,608 ms wobec 94,293 ms. W obu przypadkach odnotowano zero alokacji na wątku pomiarowym. Pomiar obejmował pięć przebiegów po rozgrzewce.

## Założenia

- Zakres obejmuje dziewięć maszyn ze specyfikacji. Dla każdej ustalić wariant sprzętu i oznaczyć funkcje jako istniejące, częściowe, brakujące lub `n/a`.
- Nie zakładać zgodności na podstawie rozszerzenia pliku, podobnej nazwy portu ani samej obecności kontrolera. Adresy i sygnały potwierdzić dokumentacją sprzętową.
- Zachować działające funkcje i identyfikatory zapisanych konfiguracji. Przed zmianami CoCo uwzględnić bieżące zmiany w drzewie roboczym.
- Używać istniejących kontraktów runtime, katalogu rozszerzeń i urządzeń. Nowe kontrakty dodawać tylko po wykazaniu braku odpowiedniej operacji.

## 1. Inwentaryzacja i decyzje sprzętowe

1. Dla `svi`, `atom`, `creativision`, `sordm5`, `einstein`, `mtx`, `bbcmicro`, `oric`, `coco` sporządzić macierz modeli i peryferiów. Zapisać źródło mapy adresowej, bity, polaryzację, zegar, przerwania, ROM, format, tryb odczytu lub zapisu, legalny obraz testowy i status implementacji. Brak obrazu lub ROM oznaczyć jako blokadę odbioru.
2. Sprawdzić istniejące magistrale, sesje i testy wskazane w analizie. Osobno rozstrzygnąć warianty CoCo/Dragon, BBC z kontrolerem dyskowym oraz rozszerzenia SVI/MTX/Atom.
3. Ustalić dla CreatiVision, czy istnieje sprzęt do objęcia zakresem. Brak sprzętu udokumentować jako `n/a`.

**Odbiór** — każda pozycja ma źródło i jednoznaczny zakres. Niepotwierdzone porty pozostają otwartymi zadaniami.

## 2. Wspólna infrastruktura nośników

1. Sprawdzić `IEmulatorRuntimeController`, `RasterMachineViewModel`, `MediaLocks`, `MediaFileVersion` i istniejące implementacje sesji. Ustalić formaty i tryb zapisu dla każdego napędu.
2. Przy montowaniu najpierw zająć `MediaLocks.Sync`, potem blokadę sesji i wykonać `MediaLocks.Claim`. Dotyczy to również nośników tylko do odczytu. Przy zapisie użyć `MediaFileVersion.Of` przy wczytaniu, `PathToWrite` i `Wrote`, zachować ścieżkę po konflikcie i zgłosić ją użytkownikowi. Zwolnić zasoby przy usuwaniu kopii maszyny.
3. Zweryfikować zapis i odtworzenie pozycji taśmy, stanu kontrolera, wyboru napędu i zamontowanych obrazów podczas aktywnego transferu. Sprawdzić starsze stany tam, gdzie zmienia się ich format. Przetestować kolejność blokad przy równoczesnym montowaniu i zwalnianiu nośników.

**Odbiór** — testy montowania, odmowy przy zajętym pliku, zapisu po zmianie pliku zewnętrznego i odtworzenia stanu przechodzą.

## 3. Istniejące napędy i kasety

1. Einstein — przenieść obsługę `.dsk` z pola kartridża do napędów w `EinsteinEmulatorSession`, VM i XAML. Zachować istniejące mapowanie FDC i sprawdzić, czy montowanie wymaga resetu. Odtworzyć starsze stany i konfiguracje z obrazem zapisanym jako kartridż, z testem migracji.
2. BBC Micro — przetestować istniejący WD1793 i dwa napędy, ustalić profile kontrolerów i formaty. Zachować ograniczenie tylko do odczytu do czasu wdrożenia bezpiecznego zapisu.
3. Oric — przetestować TAP, ruch silnika, CB1, obrazy dysków i stan w połowie taśmy. Uzupełnić brakujące dane snapshotu, jeśli test potwierdzi utratę pozycji.

**Odbiór** — rzeczywisty odczyt przez rejestry, poprawne montowanie przez MCP, brak regresji istniejącego UI i stanów.

## 4. Kasety pozostałych maszyn

1. CoCo/Dragon — potwierdzić CA2, wejście kasety i wyjście DAC dla obu profili; dodać dekoder CAS/WAV w magistrali i obsługę sesji, VM oraz `DriveTile`.
2. SVI — potwierdzić połączenie PPI/PSG i format CAS; podłączyć przebieg do właściwych wejść i sterowania silnikiem.
3. Atom — potwierdzić CUTS oraz obsługiwane warianty UEF/TAP/WAV. Rozdzielić dekodowanie formatu od taktowania magistrali.
4. Sord M5 i MTX — ustalić protokół i dekodowanie portów, następnie podłączyć przebieg kasety i sterowanie. Nie zakładać zgodności formatów wyłącznie na podstawie `.cas`.
5. BBC Micro — wdrożyć wspólny ACIA 6850 i Serial ULA dla kasety i RS-423. Określić obsługę bloków UEF, w tym `0x0104`, `0x0111`, oraz reakcję na nieobsługiwane bloki.

**Odbiór** — testy czasu, polaryzacji, zatrzymania i przewijania oraz uruchomienie programu z nazwanego obrazu testowego dla każdego potwierdzonego profilu. Brak obrazu lub ROM blokuje odbiór tego profilu.

## 5. Rozszerzenia dyskowe

1. CoCo/Dragon — wybrać właściwą kartę FDC, ROM i mapę zatrzasku dla każdego profilu. Sprawdzić konflikty z kartridżem.
2. SVI i MTX — dodać wybrany kontroler jako rozszerzenie z właściwymi portami i ROM. Zweryfikować geometrię obrazów i sygnały wyboru napędu.
3. Atom — zweryfikować 8271, DOS ROM i pamięć rozszerzenia. Użyć istniejącego układu, jeśli jest dostępny i zgodny, w przeciwnym razie zaplanować osobny model.
4. Powiązać urządzenia z `ExpansionDefinition`/`ExpansionSet`, sesją i kafelkami napędów. Sprawdzić podłączenie, odłączenie, reset i odtworzenie ustawień.

**Odbiór** — odczyt sektorów przez CPU, wybór napędu i przerwania zgodne ze sprzętem. Zapis testować dla profili i formatów oznaczonych jako zapisywalne w macierzy. MCP widzi rozszerzenie i nośniki.

## 6. Drukarki i porty szeregowe

1. Dla Oric, BBC, Atom, Dragon, Einstein, SVI, Sord M5 i MTX potwierdzić fizyczny interfejs drukarki. Podłączyć `PrintCapture` przez `PrinterHost` do linii danych, strobe i ACK właściwego układu.
2. Dla BBC wykorzystać ACIA z etapu 4. Dla Einstein sprawdzić rzeczywisty układ szeregowy. Dla CoCo/Dragon potwierdzić linie i sposób próbkowania. Dla SVI/MTX/Oric ustalić konkretne rozszerzenia szeregowe.
3. Połączyć transport z `SerialLink` i fabrykami urządzeń. Udostępnić kontrolery drukarki i serial w VM, dodać UI oraz lokalizacje pl/en.

**Odbiór** — bajt wysłany przez emulowany rejestr trafia do wydruku lub urządzenia szeregowego. Dla portu szeregowego testować także drogę host→CPU. Sprawdzić gotowość, handshake, przerwania, przełączanie trybu BBC oraz odłączenie, reset i odtworzenie stanu podczas transferu.

## 7. Odbiór i dokumentacja

1. Uruchomić testy projektów maszyn i modułów oraz zmienionych urządzeń. Budować tylko dotknięte projekty, uwzględniając konsumentów zmienionych kontraktów.
2. W działającej aplikacji sprawdzić `machines_control`, `emulator_media`, `emulator_control`, rzeczywiste ładowanie i transmisję. Obejrzeć zrzuty UI po zmianie XAML.
3. Zmierzyć koszt wyłączonych rozszerzeń i zmian w gorących ścieżkach. Zaktualizować checklistę, roadmapę, karty maszyn i pokrycie MCP, uruchomić walidację dokumentacji.

### Weryfikacja lokalna 2026-12-21

Testy zmienionych projektów maszyn, urządzeń i siedmiu modułów zakończyły się kodem 0. Wyjątkiem jest `ChipDemos`: 615 zaliczonych, 2 pominięte i 2 nieudane. Oba niepowodzenia obejmują scenariusz `fm-algorithms` demonstracji dźwięku Mega Drive, który sprawdza wyciszenie YM2612. Kod tego scenariusza i układu nie był zmieniany w ramach prac nad peryferiami.

Kompilacja aplikacji zakończyła się bez ostrzeżeń i błędów. MCP potwierdził transmisję SI-5, transfer FDX, odczyt kasety SVI oraz zapis i odtworzenie FD-5 w trakcie odczytu i zapisu. Diagnostyczny ROM FD-5 wymagał obsługi NMI, aby po konfiguracji PI-5 wracać do programu testowego. Sprawdzono też przełącznik PI-5 w widoku WPF i obejrzano zrzut ekranu.

Dostarczone ROM-y FD-5 i CoCo RS-232 zweryfikowano sumami MAME. Testy lokalne i MCP potwierdziły wykonanie firmware FD-5, odbiór bajtu PI-5 oraz menu i echo terminala CoCo. Rozruch dysku FD-5 oraz odbiór SI-5 i FDX nadal wymagają odpowiednich ROM-ów, programów lub nośników. Odbiór HDX i mechanizmu PT-5 wymaga dokumentacji protokołów. Szczegóły pozostałych kryteriów zawierają [karty peryferiów](peripheral-gaps/README.md).

## Zależności i ryzyka

Etap 1 poprzedza implementację sprzętu. Etap 2 jest potrzebny przed włączeniem zapisu. Etapy 3–6 można dzielić według maszyny po potwierdzeniu sprzętu, zachowując wspólny ACIA BBC. Brak ROM lub obrazu testowego blokuje odbiór danej maszyny i powinien zostać jawnie zgłoszony. Wynik checklisty 20/20 nie zastępuje testu peryferiów.
