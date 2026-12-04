# Przegląd bezpieczeństwa sieci emulowanych maszyn (hub i SLIRP)

Stan: **projekt do akceptacji właściciela, bez kodu.** Etap 5 zadania T16 (`docs/import/T16-pc386.md`) nie startuje, dopóki właściciel nie odpowie na pytania z §8. Dziś jest tylko karta NE2000 z backendem `net-none` (bez łącza), zob. [ne2000.md](ne2000.md).

## 1. Co chcemy dodać

1. **Hub** (`net-hub`): wirtualna sieć warstwy 2 (ramki Ethernet) między kopiami maszyn w tej samej aplikacji. Nic nie wychodzi poza proces.
2. **SLIRP / NAT** (`net-slirp`): gość dostaje własną małą sieć (np. 10.0.2.0/24: DHCP, DNS, brama), a aplikacja tłumaczy jego ruch na zwykłe połączenia z sieci komputera (TCP, UDP, ICMP). To jedyny element, który **otwiera gniazda na komputerze użytkownika**.

Zasady wyjściowe (z `AGENTS.md` i decyzji właściciela): sieć domyślnie wyłączona, zgoda użytkownika w panelu, nigdy z MCP, adresy lokalne zablokowane, wszystko widoczne w logach i w stanie tylko do odczytu.

## 2. Wzorzec, na którym się opieramy (jak działa `modem-tcp`)

Sprawdzone w kodzie (`ModemPeripheral.cs`, `SerialDevicesModule.cs`, `HostNetworkPolicy.cs`, `SerialPortViewModel.cs`):

- **Zgoda per wtyczka:** pole wyboru "Allow network connections" w panelu szeregowym (`SerialNetworkConsentCheckBox`) startuje **wyłączone przy każdym podłączeniu**. Żadna akcja MCP go nie ustawia; MCP tylko czyta (`serial.networkConsent`). Bez zgody wybranie numeru daje `NO CARRIER` i **żadne gniazdo nie powstaje**; sprawdzenie jest przed utworzeniem gniazda, więc program w emulatorze, panel i MCP przechodzą tą samą bramką.
- **Adresy lokalne:** `HostNetworkPolicy.IsLocalTarget` blokuje loopback, `0.x.x.x`, link-local (169.254/16 i fe80::/10) i `::`; `LocalAddresses()` dodaje adresy własnych kart sieciowych tego komputera. Wyjątek tylko przez ustawienie `SerialDevices:AllowLocalTargets=true` (zmienna `SerialDevices__AllowLocalTargets`), domyślnie `false`. Powód: program w emulatorze nie może dotrzeć do usług ufających lokalnym wywołaniom, np. do własnego serwera MCP aplikacji (127.0.0.1:51923).
- **Rozwiązanie nazwy raz:** nazwa jest zamieniana na adresy jednokrotnie, adresy są filtrowane i dopiero do nich następuje połączenie (nie ma ponownego rozwiązania, więc DNS rebinding nie obchodzi filtra).
- **Limity:** kolejki 64 KiB, czas na nawiązanie połączenia 10 s, jedno połączenie na modem, wszystko poza wątkiem emulacji.
- **Brak nasłuchu:** modem tylko dzwoni; `Spectranet` dodatkowo odrzuca `LISTEN` i odbiera UDP tylko od adresów, do których sam wysłał.

**Luka tego wzorca, ważna dla SLIRP:** `HostNetworkPolicy` **nie blokuje sieci prywatnych** (10/8, 172.16/12, 192.168/16, 100.64/10 CGNAT, ULA fc00::/7). Dla jednego połączenia z modemu użytkownik wpisuje adres sam i to wystarcza. Dla SLIRP gość wybiera adresy sam i może skanować domową sieć (router, drukarki, NAS, usługi w firmie), więc **SLIRP wymaga ostrzejszej polityki** (§5).

## 3. Zagrożenia

### 3.1. Hub

| Zagrożenie | Skutek | Środek |
|---|---|---|
| Ramka większa niż MTU, śmieciowa lub zła długość | błąd w kopii odbiorcy, awaria | walidacja długości (60-1518 B + zapas), odrzucenie reszty |
| Zalew ramek jednej kopii (pętla broadcastu, zła konfiguracja) | zapchanie CPU i pamięci wszystkich kopii | ograniczone kolejki per port (np. 64 ramki, najstarsze odrzucane), limit ramek/s per port |
| Pętla L2 (dwa porty tej samej kopii, most) | burza broadcastu | hub nie odsyła ramki na port nadawcy; jeden port huba na kartę |
| Podszywanie się pod MAC innej kopii | zamieszanie w sieci gości | akceptowane (sieć testowa), ale MAC kopii unikalny z automatu; dwie karty z tym samym MAC: ostrzeżenie w logu |
| Hub przez MCP łączy kopię z kimś spoza aplikacji | wyciek | hub **nie ma** żadnego gniazda; żyje w pamięci procesu |
| Dostęp przez wątki (kopie na różnych wątkach) | wyścigi, zawieszenie | kolejki bez blokad na gorącej ścieżce lub krótka sekcja; test obciążeniowy |

Ryzyko całego huba jest małe: brak gniazd, brak parsowania protokołów wyższych warstw. Jedyna zgoda: sam wybór `net-hub` w konfiguracji (jak dziś `net-slirp`), bez ruchu poza proces.

### 3.2. SLIRP

| Zagrożenie | Skutek | Środek |
|---|---|---|
| Gość skanuje sieć domową / łączy się z routerem, NAS, drukarką | atak z komputera użytkownika na jego sieć | blokada adresów lokalnych **i prywatnych** domyślnie (§5), ustawienie dla wyjątków |
| Gość łączy się z 127.0.0.1 hosta (serwer MCP aplikacji, bazy, panele admina) | pełne przejęcie aplikacji lub usług lokalnych | zawsze blokowane przy domyślnym ustawieniu; to samo co `modem-tcp` (`AllowLocalTargets`) |
| Odwzorowanie bramy NAT (10.0.2.2) na hosta (typowe w SLIRP: "10.0.2.2 = host") | to samo co powyżej, tylnymi drzwiami | **nie** implementować aliasu hosta; brama odpowiada tylko ARP, DHCP, DNS, ICMP echo |
| DNS: gość rozwiązuje nazwę na adres prywatny (DNS rebinding) | obejście filtra nazw | filtr działa na adresach **po** rozwiązaniu, połączenie z tym samym adresem; odpowiedzi DNS z adresem zablokowanym są zamieniane na NXDOMAIN lub odrzucane |
| Przekaźnik DNS używa resolvera hosta | wyciek nazw wewnętrznych (firmowych) do gościa i odwrotnie | resolver tylko przez `Dns.GetHostAddressesAsync`, bez przekazywania surowych pakietów DNS; opcjonalnie zablokowany typ zapytań (np. AXFR) |
| Parser pakietów (IP, TCP, UDP, DHCP, DNS, ICMP, ARP) napisany ręcznie, dane od niezaufanego gościa | awaria, przepełnienie indeksu, nadmierna alokacja | parser na `ReadOnlySpan<byte>` z jawnymi sprawdzeniami długości, brak `unsafe`, limity długości i liczby opcji, testy z losowymi/uszkodzonymi pakietami (fuzz) |
| Zbyt wiele połączeń TCP/UDP otwartych przez gościa (wyczerpanie gniazd i pamięci) | zablokowanie sieci hosta, awaria aplikacji | limity: np. 64 jednoczesne połączenia TCP, 128 przepływów UDP, 8 nowych połączeń/s, czasy bezczynności (TCP 5 min, UDP 30 s), kolejki per połączenie (64 KiB) |
| Zalew pakietów, duże pasmo (DoS na łącze lub na inne maszyny przez NAT) | użycie łącza użytkownika, skargi dostawcy | limit przepustowości (np. 4 Mb/s w obie strony, konfigurowalny), limit pakietów/s |
| Ruch na porty wrażliwe (SMTP 25 z hosta użytkownika, SMB 445, RDP 3389, 22 itd.) | spam, wyciek NTLM przez SMB, skanowanie | domyślna lista zablokowanych portów docelowych: 25, 135-139, 445, 3389, 5985/5986 itd.; zmiana tylko w ustawieniu aplikacji |
| UDP/broadcast/multicast do sieci hosta | skanowanie i zalew sieci lokalnej | broadcast i multicast **zawsze** blokowane na wyjściu |
| Nasłuch na hoście (przekierowanie portów "host -> gość") | otwarcie portu komputera na sieć | **nie w pierwszej wersji**; jeśli kiedyś: osobna zgoda, tylko 127.0.0.1, domyślnie wyłączone |
| Odwrotny ruch (odpowiedzi) niepasujące do przepływu | wstrzyknięcie ruchu do gościa | akceptowane tylko odpowiedzi do istniejącego przepływu NAT |
| ICMP echo (ping) na host / sieć | skanowanie | ICMP echo tylko do adresów dozwolonych przez tę samą politykę, bez surowych gniazd (`System.Net.NetworkInformation.Ping`), z limitem 1/s |
| IPv6 | obejście filtrów IPv4 | w pierwszej wersji **bez IPv6** w SLIRP (gość IPv4 only); polityka adresów obejmuje IPv4-mapped IPv6 (`Normalize`) |
| Zgoda "zapamiętana" między sesjami | zapomniany otwarty kanał | zgoda per kopia, **zawsze wyłączona po starcie** i po resecie karty; widoczny wskaźnik gdy aktywna |
| Brak śladu co gość robi | nie da się zbadać nadużycia | log połączeń (§6) |

## 4. SLIRP: biblioteka czy własna implementacja

| Kryterium | Własny SLIRP w C# (jak w wpf-app, ok. 2,8 tys. linii) | `libslirp` (C, natywna) przez P/Invoke | Gotowa biblioteka .NET |
|---|---|---|---|
| Zależność NuGet / licencja | brak (tylko BCL: `System.Net.Sockets`); nic do licencjonowania | natywna DLL do zbudowania i dołączenia (licencja BSD-3-Clause, własna kompilacja dla Windows x64/arm64); nowa zależność w łańcuchu dostaw | nie znalazłem utrzymywanej, sprawdzonej biblioteki, nie rekomenduję |
| Powierzchnia ataku | parser w kodzie zarządzanym (błąd = wyjątek, nie wykonanie kodu); kod mały i nasz, ale **mało sprawdzony** | duży kod w C (historia luk w parserach), błąd = zdalne wykonanie kodu w procesie aplikacji; trzeba śledzić aktualizacje bezpieczeństwa | nieznana |
| Kontrola polityki (adresy, porty, limity, log) | pełna: filtr w jednym miejscu przed `Socket` | libslirp sama otwiera gniazda hosta (własny `connect`); filtr adresów trzeba wstawić przez wywołania zwrotne, a część ruchu (np. DNS, przekierowania) omija nasz kod | zależy |
| Wydajność | wystarczająca dla NE2000 (10 Mb/s ISA) | wyższa, niepotrzebna | - |
| Ryzyko przeniesienia kodu z wpf-app | kod **nieprzeglądany** pod kątem naszej polityki (nie czytałem go szczegółowo przy tym dokumencie); musi przejść przegląd i testy z §7 | brak | - |
| Przenośność | działa wszędzie gdzie .NET | zależna od platformy i architektury | - |

**Rekomendacja:** własna implementacja w C# (przeniesienie z wpf-app **po** przeglądzie i z poprawkami polityki z §5). Powody: brak natywnej zależności i licencji, błędy parsera w kodzie zarządzanym nie dają wykonania kodu, cała polityka (adresy, porty, limity, log, zgoda) w jednym miejscu przed każdym `Socket`. Koszt: trzeba napisać testy parserów i polityki (§7). `libslirp` odrzucone ze względu na kod natywny i gniazda otwierane poza naszą bramką.

## 5. Projekt polityki (SLIRP)

Jedna klasa `HostNetworkGate` (rozszerzenie `HostNetworkPolicy`), jedyne miejsce, w którym wolno otworzyć gniazdo; testy pilnują, że `Socket`/`TcpClient`/`UdpClient` w `Emu.Devices.Network` nie występują poza nią (jak test wymuszający `FileDialogs.Show`).

1. **Zgoda per kopia maszyny** w panelu PC (pole "Allow network connections", np. `PcNetworkConsentCheckBox`, wzór: `SerialNetworkConsentCheckBox`): startuje wyłączone przy każdym starcie maszyny, resecie karty i zmianie backendu; żadna akcja MCP go nie ustawia. MCP tylko czyta w polu `network` (`consent`, `backend`, `requestedBackend`, liczniki, ostatni błąd). Bez zgody backend zachowuje się jak `net-none` (gość widzi sieć, DHCP działa lokalnie w ramach NAT, ale **żaden pakiet nie opuszcza procesu**; DNS i połączenia dostają odmowę/timeout).
2. **Adresy docelowe** (po rozwiązaniu nazwy), domyślnie blokowane: loopback, `0.0.0.0/8`, link-local, **adresy własne tego komputera**, **prywatne i współdzielone: 10/8, 172.16/12, 192.168/16, 100.64/10, ULA**, multicast, broadcast, zarezerwowane (240/4). Dozwolone wyłącznie publiczne adresy unicast. Wyjątki tylko przez ustawienia aplikacji (rozdzielone): `Network:AllowLocalTargets` (loopback, jak `SerialDevices:AllowLocalTargets`) i `Network:AllowPrivateTargets` (sieci prywatne); oba domyślnie `false`, oba pojawiają się w logu przy starcie, gdy są `true`. Bez zmiany pliku nie da się ich włączyć z panelu ani z MCP.
3. **Porty docelowe:** lista zablokowanych (25, 135-139, 445, 3389, 5985-5986, 23 opcjonalnie), reszta dozwolona.
4. **Limity (domyślne, w ustawieniach):** 64 jednoczesne połączenia TCP, 128 przepływów UDP, 8 nowych połączeń/s, bezczynność TCP 5 min i UDP 30 s, kolejka 64 KiB per połączenie, przepustowość 4 Mb/s, ICMP 1/s, DNS 10 zapytań/s, wszystkie operacje poza wątkiem emulacji.
5. **Brak nasłuchu** na hoście (żadnego `Listen`, żadnego przekierowania portów) w pierwszej wersji. Wyjście UDP tylko do adresów, na które gość wysłał, z limitem czasu.
6. **Brama NAT** (10.0.2.2) odpowiada tylko na ARP, DHCP, DNS i ping; nie jest aliasem hosta. DHCP: jedna dzierżawa, bez opcji kierujących do hosta.
7. **IPv4 tylko** w pierwszej wersji; wejście IPv6 z gościa jest odrzucane i liczone.
8. **Wyłączenie:** zdjęcie zgody lub reset zamyka wszystkie gniazda (anulowanie tokenem), liczniki w stanie.

## 6. Logowanie i obserwowalność

- `[LoggerMessage]` (poziom Information) przy: włączeniu i wyłączeniu zgody, każdym **nowym** połączeniu wychodzącym (kopia, protokół, adres docelowy po rozwiązaniu, port), odmowie z powodem (`local`, `private`, `port`, `limit`, `rate`), przekroczeniu limitu, błędzie parsera (z licznikiem, nie z treścią pakietu). Nie wolno logować zawartości pakietów ani nazw DNS powyżej poziomu Debug.
- Limit logowania: odmowy zliczane, a do logu trafia podsumowanie raz na 10 s, żeby gość nie zalał dziennika.
- Stan w `emulator_control` (tylko odczyt): `backend`, `requestedBackend`, `consent`, liczniki (połączenia otwarte/razem, odmowy per powód, bajty), ostatni błąd. Kontrakt rozszerza `IEmulatorNetworkStatus` w `EmulatorExtensionContracts.cs`.
- Widoczny wskaźnik w panelu, gdy zgoda jest włączona.

## 7. Plan testów

1. **Polityka adresów** (jednostkowe, bez sieci): tabela adresów (loopback, `127.0.0.2`, `::1`, `::ffff:127.0.0.1`, link-local, `10.x`, `172.16-31.x`, `192.168.x`, `100.64.x`, `0.x`, multicast, broadcast, adres własny karty, publiczny `93.184.216.34`) dla wszystkich kombinacji dwóch ustawień.
2. **Zgoda:** bez zgody żadne gniazdo nie powstaje (licznik `Socket` w fałszywej fabryce = 0, jak w testach `modem-tcp`); zgoda znika po resecie i po restarcie maszyny; MCP nie może jej ustawić (test narzędzia: brak takiej akcji).
3. **Dowód braku gniazd poza bramką:** test analizujący kod (wzór: `FileDialogs.Show`) i test z fałszywą fabryką gniazd, która liczy wywołania.
4. **Parsery (SLIRP):** poprawne i uszkodzone pakiety ARP, IPv4 (zła długość nagłówka, fragmenty, opcje), UDP, TCP (opcje, flagi), DHCP (opcje bez końca, za długie), DNS (wskaźniki kompresji w pętli, za długie etykiety), ICMP; test losowy (stały ziarno, ok. 100 tys. pakietów) nie może rzucić wyjątku poza oczekiwanym ani zaalokować ponad limit.
5. **Limity:** 65. połączenie TCP odrzucone, 9. połączenie w sekundzie odrzucone, przepustowość nie przekracza limitu (zegar wstrzykiwany), bezczynne przepływy znikają.
6. **DNS rebinding:** nazwa rozwiązana na adres prywatny/loopback jest odrzucana, połączenie idzie tylko do adresu sprawdzonego.
7. **Hub:** dwie kopie wymieniają ramki; ramka nie wraca do nadawcy; zalew jednego portu nie wstrzymuje drugiego (limit kolejki); zła długość ramki odrzucona; brak gniazd.
8. **E2E na pętli** (tylko z `Network:AllowLocalTargets=true` w teście, lokalny serwer TCP/UDP w teście): gość z NE2000 pobiera dzierżawę DHCP, rozwiązuje nazwę, łączy się; ten sam scenariusz bez zgody kończy się odmową bez gniazda.
9. **Wydajność:** karta wyłączona lub `net-none` nie zmienia pomiaru `AtBus` (jak w etapie 4); przepustowość SLIRP i alokacje na pakiet zmierzone przed i po (AGENTS.md).
10. **Aplikacja uruchomiona (MCP):** `emulator_control` pokazuje `consent: false`, próba połączenia z gościa bez zgody nie tworzy gniazda; po zaznaczeniu pola (ręcznie, przez właściciela) działa tylko ruch do adresów publicznych; log zawiera wpisy. Tego nie da się sprawdzić testem jednostkowym, więc to krok ręczny przy odbiorze etapu.

## 8. Rekomendacja i kolejność

1. Najpierw **hub** (mały, bez gniazd, niskie ryzyko): `net-hub`, bez zgody (zgoda nie ma tu zastosowania, bo nic nie opuszcza procesu), z limitami kolejek.
2. Potem **SLIRP, własny w C#**, z `HostNetworkGate`, zgodą per kopia, domyślną blokadą adresów lokalnych i prywatnych, limitami i logiem z §5-6. Kod z wpf-app wchodzi dopiero po przeglądzie linia po linii pod kątem tej polityki; dopuszczenie: wszystkie testy z §7 zielone.
3. Bez przekierowania portów i bez IPv6 w pierwszej wersji; osobne decyzje, jeśli będą potrzebne.
4. Dokument i `AGENTS.md`: po zatwierdzeniu dopisać zasadę zgody sieciowej PC obok zasady `modem-tcp`.

## 9. Pytania do właściciela

1. **Sieci prywatne:** czy SLIRP ma domyślnie blokować także 10/8, 172.16/12, 192.168/16 (domowy router, NAS, drukarki), z wyjątkiem tylko przez `Network:AllowPrivateTargets`? Rekomendacja: tak. To ostrzejsze niż `modem-tcp`; inaczej gość może skanować Twoją sieć domową.
2. **Wyjątki z poziomu aplikacji:** czy loopback i sieci prywatne mogą być odblokowane **tylko plikiem ustawień / zmienną środowiskową** (jak `SerialDevices__AllowLocalTargets`), a nie polem w panelu? Rekomendacja: tak, panel ma tylko zgodę ogólną.
3. **Zgoda:** czy ma być per kopia maszyny i zawsze wyłączona po starcie (jak `modem-tcp`), bez zapamiętywania? Rekomendacja: tak. Ewentualne zapamiętywanie byłoby wyjątkiem od wzorca.
4. **Własny SLIRP czy `libslirp`:** czy zatwierdzasz własną implementację w C# (bez zależności natywnych)? Rekomendacja: tak.
5. **Zablokowane porty:** czy domyślna lista (25, 135-139, 445, 3389, 5985-5986) jest właściwa, czy dodać 22 i 23, czy odwrotnie dopuścić prawie wszystko? Rekomendacja: lista jak wyżej, 22 i 23 dozwolone.
6. **Limity:** czy 64 połączenia TCP, 128 przepływów UDP, 8 nowych połączeń/s i 4 Mb/s to dobre wartości domyślne? Rekomendacja: tak, w ustawieniach do zmiany.
7. **Przekierowanie portów (host -> gość):** czy w ogóle kiedykolwiek? Rekomendacja: nie w tej wersji; jeśli tak, to osobny przegląd i osobna zgoda.
8. **IPv6 w SLIRP:** pominąć w pierwszej wersji? Rekomendacja: tak.
9. **Hub:** czy hub wymaga własnej zgody, czy wystarczy wybór `net-hub` w konfiguracji (ruch tylko w pamięci aplikacji)? Rekomendacja: wystarczy wybór; zgody wymaga tylko SLIRP.
10. **Przegląd kodu wpf-app:** czy po zatwierdzeniu tego dokumentu mam przeprowadzić przegląd istniejącego SLIRP z wpf-app (przed przeniesieniem) i zgłosić wnioski osobno? Rekomendacja: tak, to warunek wejścia kodu do repo.

## 10. Czego ten dokument nie sprawdza

- Kodu SLIRP z wpf-app nie czytałem szczegółowo przy pisaniu (rozmiary i brak P/Invoke wzięte z `T16-pc386.md`); ocena jego jakości to punkt 10 pytań.
- Wartości limitów są propozycją, nie pomiarem; do potwierdzenia na NE2000 (ISA, ok. 10 Mb/s).
- Zachowanie systemu operacyjnego przy wielu gniazdach i zapory Windows nie były testowane.
