# Plan wykonania: WiC64 i RR-Net dla Commodore 64

## Cel i zakres

Ukończyć obsługę WiC64 i RR-Net w `wpfApp4`, zweryfikować ją oraz zapisać w dwóch osobnych commitach: po jednym na urządzenie. Niniejszy dokument jest planem wykonawczym do [WiC64](../wic64.md) i [RR-Net](../rr-net.md); szczegóły protokołów pozostają w tych dokumentach. Zadanie nie obejmuje dalszej implementacji FujiNet ani Spectranet. Istniejących zmian dotyczących tych urządzeń nie usuwać ani nie włączać do commitów C64.

**Decyzja otwarta:** zakres sieci RR-Net. Wariant podstawowy obejmuje wirtualny przełącznik między emulowanymi C64. Dostęp do internetu wymaga dodatkowego wyboru i wykonania bramy; nie wolno uznać go za ukończony na podstawie testu samego przełącznika. Do czasu decyzji można wykonywać wszystkie wspólne prace i testy, lecz nie należy deklarować zakończenia wariantu z internetem.

## Stan wyjściowy

Stan opisuje zastane, niezacommitowane zmiany; przed pracą należy ponownie sprawdzić `git status` i aktualne pliki. Oba urządzenia współdzielą zmodyfikowane pliki sesji C64, widoku, kontraktów MCP i zasobów. W drzewie są także zmiany Atari/FujiNet. Nie zakładać, że cały zmodyfikowany plik należy do jednego urządzenia.

### WiC64

- Są wstępne implementacje portu użytkownika, protokołów R/E/W, HTTP, TCP, wyboru w UI i MCP oraz testy. Stan polecenia, adres i status są udostępniane w UI/MCP.
- Jednorazowy test przykładu wykrywania z `wic64-library` osiągnął gałąź potwierdzającą firmware 2.x. Szczegóły wersji, budowy i ograniczenia dowodu opisuje `wic64.md`. Nie potwierdza to pozostałych programów.
- Wcześniejszy celowany test HTTP POST przeszedł dla formatów R i E. Powtórzyć testy na ostatecznej wersji; sam ten wynik nie jest odbiorem urządzenia.

### RR-Net

- Są wstępne implementacje karty CS8900a, wirtualnego przełącznika, UI/MCP i testów. Przełącznik ma kolejkę 64 ramek na port.
- Jednorazowy test oryginalnego sterownika `ip65` wykazał wykrycie karty oraz wymianę ramki rozgłoszeniowej i odpowiedzi na obu rdzeniach. Nie dowodzi działania pełnego stosu IP ani unicastu z odrębnymi MAC.
- Oryginalny sterownik bez wykrytej karty MK3 ustawia jednakowy adres dla obu maszyn. Rozwiązanie musi być zgodne z rzeczywistym interfejsem i nie może po cichu uniemożliwiać gościowi zapisu własnego MAC. Uzgodnić sprzeczność między lokalnie administrowanym adresem a formatem wykrywania MK3 na podstawie źródeł; opisać wybrany model oraz jego ograniczenia.

## Wymagania wspólne

1. Działa podłączanie i odłączanie w UI oraz przez istniejący mechanizm MCP; wybór jest odtwarzany z kopią maszyny. Konflikty zasobów są egzekwowane i czytelne dla użytkownika.
2. Reset, odłączenie i zamknięcie zwalniają zasoby oraz nie pozostawiają aktywnych operacji. Przy urządzeniu, dla którego nie da się poprawnie odtworzyć połączeń, zapis i odczyt stanu są jawnie odmawiane zgodnie z mechanizmem projektu.
3. Dokumentacja urządzeń i status emulatora odpowiadają rzeczywistym funkcjom. Wyniki testów oryginalnego oprogramowania podają wersję/revision, sposób uruchomienia i oczekiwany oraz uzyskany rezultat. Nie opisywać jednorazowego doświadczenia jako trwałego testu automatycznego.
4. Nie dodawać binarnych ROM-ów ani obrazów do Git. Gdy zadanie wymaga pobrania lub zmiany firmware/ROM-u, zastosować zasady manifestu użytkownika; zachować licencje i pochodzenie użytych programów testowych. Testy automatyczne nie mogą po cichu zależeć od lokalnych binariów ani internetu.

## WiC64: implementacja i odbiór

1. Sprawdzić obsługę PC2, FLAG2, zmiany kierunku, początku i końca ramki oraz timeoutów według wskazanych źródeł. Przetestować bajty i granice długości R, E i W, w tym długość W w kolejności BE i obsługę `.prg`. Dla E sprawdzić `$01`, `$0F`, `$28`, `$2B` oraz limit 16 MiB. Testować również przerwane, nadmiarowe i błędne ramki oraz odzyskanie gotowości do kolejnego polecenia.
2. Sprawdzić wszystkie polecenia wymienione w tabeli `wic64.md`: wersja, status i echo; HTTP GET, kodowanie, POST i timeout; TCP open/read/available/write/close; wirtualna konfiguracja i czas. Porównać format, długość, status i zachowanie błędu z dokumentacją biblioteki i firmware. Polecenia jawnie odrzucane przez projekt mają zwracać przewidywalny błąd; nie twierdzić, że działają.
3. Kontrolowany serwer testowy ma sprawdzić GET/POST z danymi binarnymi, odpowiedź, status błędu i timeout, a serwer TCP — wymianę danych, brak połączenia i zamknięcie. Lokalny adres dopuścić wyłącznie w konfiguracji testowej. Sprawdzić politykę adresów po DNS i przekierowaniach, limity, anulowanie przy resecie/odłączeniu i brak ujawniania danych hosta.
4. Oprócz testów jednostkowych uruchomić rzeczywisty program WiC64 obejmujący więcej niż samo wykrycie: wybrać konkretny program, utrwalić jego wersję/licencję i instrukcję odtworzenia, wykazać żądanie do kontrolowanego serwera oraz dokładną otrzymaną odpowiedź. Osobno wykazać przypadek W; jeśli wybrany program go nie obsługuje, użyć drugiego przykładu. Zachować informacje o ograniczeniach licencji.
5. Sprawdzić integrację z każdym rdzeniem C64, dla którego UI oferuje WiC64. Jeśli urządzenie celowo wspiera tylko jeden rdzeń, UI i dokumentacja muszą to jasno wskazywać, a drugi rdzeń nie może pozornie oferować niedziałającej opcji.

**Odbiór WiC64:** powyższe kontrole przechodzą na ostatecznym kodzie; dokumentacja wymienia świadomie nieobsługiwane polecenia i faktyczne ograniczenia. Program wykrywający firmware sam w sobie nie wystarcza.

## RR-Net: implementacja i odbiór

1. Zweryfikować mapę IO1 i wymagane rejestry CS8900a, reset, PacketPage, długości, kolejność bajtów, nadawanie, odbiór i kasowanie zdarzeń. Sprawdzić filtry unicast, broadcast, multicast/hash i promiscuous, w tym przypadek broadcastu z filtrem hash. Odróżnić zachowanie potwierdzone od przyjętych uproszczeń.
2. Zapewnić oddzielne adresy w dwóch aktywnych kopiach z oryginalnym sterownikiem `ip65`; sprawdzić rzeczywisty zapis MAC przez gościa, reset i przebudowę maszyny. Określić i opisać trwałość po odłączeniu i ponownym uruchomieniu. Nie maskować konfliktu przez test wykorzystujący wyłącznie broadcast.
3. Przetestować kolejkę 64 ramek: kolejność, pełną kolejkę, licznik odrzuceń, reset, odłączenie, ponowne podłączenie i izolację sieci. Zweryfikować liczniki wysłanych, przyjętych i odrzuconych ramek w UI/MCP względem faktycznych zdarzeń.
4. Na obu rdzeniach uruchomić dwa C64 z określoną wersją programu wykorzystującego `ip65` i odrębnymi adresami. Wymagać wymiany **unicast** w obie strony, zgodności zawartości i liczników oraz co najmniej jednego testu wyższego poziomu: ping lub UDP. Podać wersję programu, konfigurację, polecenia budowy i oczekiwany wynik; wykorzystać kontrolowane środowisko.
5. Sprawdzić wykluczanie innych kartridży i urządzeń rozszerzeń, zachowanie po resecie, zapamiętanie z kopią oraz odmowę zapisu stanu.

**Odbiór wariantu podstawowego:** powyższe kontrole przechodzą, a dokumentacja i UI jasno wskazują, że przełącznik łączy wyłącznie emulowane maszyny.

### Wariant z internetem — tylko po wyborze zakresu

Porównać `libslirp`, własną bramę i Npcap pod kątem obsługi Windows, licencji, dystrybucji i ograniczeń ruchu. Npcap oraz dostęp do fizycznej sieci wymagają odrębnej, jawnej decyzji użytkownika. W wybranym rozwiązaniu określić ARP, DHCP, DNS, UDP i TCP, limity połączeń, zamykanie zasobów i zasady dostępu do adresów lokalnych. Odbiór wymaga, aby program `ip65` uzyskał konfigurację DHCP, rozwiązał nazwę przez DNS i pobrał znaną odpowiedź HTTP z kontrolowanego serwera; testy błędów i ograniczeń sieci są częścią odbioru. Test samej wymiany ramek nie spełnia tego kryterium.

## Kolejność i walidacja

1. Przejrzeć bieżące zmiany, zależności wspólnych plików oraz obie specyfikacje. Ustalić rzeczywiste braki i dostępność narzędzi do odtworzenia testów; nie usuwać istniejących zmian użytkownika.
2. Dokończyć jedno urządzenie, wykonać jego testy, wydzielić jego zmiany i utworzyć pierwszy commit. Następnie wykonać to samo dla drugiego. Kolejność wybrać zgodnie z zależnościami; współdzielony kod umieścić w pierwszym commicie, który go potrzebuje, bez funkcji drugiego urządzenia.
3. Dla każdej wersji uruchomić odpowiednie testy z projektów `tests/Emulation/WpfApp4.Emu.Machines.C64.Tests` i `tests/Modules/WpfApp4.Modules.Emulator.Tests`; przy zmianie wspólnej polityki sieci także celowane testy `tests/Modules/WpfApp4.Modules.SerialDevices.Tests`, a dla MCP odpowiednie testy `tests/WpfApp4.Tests`. Dobierać filtry do rzeczywistych nazw testów; sprawdzić, czy liczba uruchomionych testów nie wynosi zero. Nie uruchamiać domyślnie testów Slow ani wymagających lokalnych ROM-ów.
4. Po połączeniu obu zmian wykonać `dotnet build WpfApp4.slnx` oraz odpowiednie testy integracyjne i testy oryginalnego oprogramowania. Zapisać polecenia i wynik; w razie niepowodzenia usunąć przyczynę lub precyzyjnie opisać przeszkodę.
5. Dla wspólnych plików przygotować indeks selektywnie, obejrzeć `git diff --cached` i sprawdzić, czy każdy commit jest spójny i kompiluje się z poprzednim. Nie włączać zmian FujiNet/Spectranet ani niezwiązanych danych. Jeśli nie da się bezpiecznie rozdzielić zmian, wyjaśnić konkretną zależność zamiast tworzyć mylące commity.

## Warunek zakończenia

Dwa osobne commity istnieją; każdy odpowiada jednemu urządzeniu. Kod, UI, MCP, testy i dokumentacja są zgodne; oba commity oraz wynik końcowy zostały zweryfikowane. Wynik końcowy podaje identyfikatory commitów, przeprowadzone testy, zrealizowany wariant sieci RR-Net i wszelkie niespełnione kryteria. Otwarte kryterium lub niewybrany wymagany wariant oznacza pracę nieukończoną, a nie zaliczoną na podstawie częściowych testów.

## Wykorzystanie istniejących implementacji

Przed implementacją każdego brakującego zachowania sprawdzić odpowiedni kod referencyjny, ustalić rewizję i zapisać w dokumentacji plik, badane zachowanie oraz wynik porównania. Kod innych projektów traktować jako wskazówkę i materiał do testów, nie jako dowód zgodności ze sprzętem: w razie różnic porównać dokumentację urządzenia, firmware i zachowanie programu użytkowego. Nowe przypadki brzegowe potwierdzać testami w tym projekcie.

| Urządzenie | Źródło | Co sprawdzić |
|---|---|---|
| WiC64 | [Firmware WiC64: `userport.cpp`](https://github.com/WiC64-Team/wic64-firmware/blob/master/wic64/userport.cpp) i pozostałe pliki [firmware](https://github.com/WiC64-Team/wic64-firmware) | Uzgadnianie PC2/FLAG2, ramki, polecenia, timeouty, błędy i różnice starszego protokołu W. |
| WiC64 | [Biblioteka i przykłady WiC64](https://github.com/WiC64-Team/wic64-library) | Oczekiwania programów 6502, formaty danych i konkretne scenariusze do odtworzenia. |
| WiC64 | [Implementacja WiC64 w VICE](https://github.com/VICE-Team/svn-mirror/blob/main/vice/src/userport/userport_wic64.c) | Porównanie emulacji portu, stanów i obsługi sieci; różnice z firmware zapisać i rozstrzygać świadomie. |
| RR-Net | [CS8900 w VICE](https://github.com/VICE-Team/svn-mirror/blob/main/vice/src/core/cs8900.c) oraz powiązane pliki `cs8900io.c` i `clockport-rrnet.c` w repozytorium VICE | Mapowanie rejestrów, bufory, zdarzenia, reset i filtry. Sprawdzić ograniczenia VICE względem sprzętu. |
| RR-Net | [Sterownik CS8900A w ip65](https://github.com/cc65/ip65/blob/main/drivers/cs8900a.s) i [sterownik RR-Net](https://github.com/cc65/ip65/blob/main/drivers/rr-net.s) | Rzeczywista kolejność dostępu do rejestrów, wykrywanie MK3 i MAC oraz przypadki dla testu dwóch maszyn. |

Przed kopiowaniem lub adaptacją kodu sprawdzić licencję konkretnego pliku i zgodność z projektem oraz zachować wymagane informacje o autorstwie i licencji. W przypadku niepewności stosować niezależną implementację opartą na opisanym zachowaniu; nie przenosić fragmentów VICE objętych GPL bez uprzedniego ustalenia zgodności licencyjnej. Zależności i programy testowe również wymagają sprawdzenia licencji i sposobu dystrybucji. Nie deklarować zgodności wyłącznie dlatego, że rozwiązanie działa podobnie do innego emulatora.

## ROM-y w testach

ROM-ów i firmware nigdy nie dodawać do repozytorium ani do commitów. Wolno użyć lokalnych ROM-ów wyłącznie do testów; nie zastępować ani nie modyfikować istniejących plików użytkownika. Jeśli test wymaga pozyskania nowego pliku, zapisać go lokalnie poza śledzonymi plikami Git i zastosować wymagania użytkownika dotyczące manifestu, źródła, rozmiaru i SHA-256. Testy zależne od lokalnych ROM-ów uruchamiać wtedy, gdy są potrzebne do weryfikacji zadania; wyraźnie opisać ich wymagania oraz wynik.
