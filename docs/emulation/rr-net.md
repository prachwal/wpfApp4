# RR-Net dla Commodore 64

Oryginalny sterownik RR-Net z ip65 działa na obu rdzeniach C64. Dwie kopie maszyny podłączone do przełącznika w tej samej aplikacji mogą wymieniać pakiety Ethernet. Test odbiorczy sprawdza ARP oraz żądanie i odpowiedź UDP unicast. Zakres dostępu do internetu pozostaje otwarty. Implementacja nie zawiera bramy ani dostępu do fizycznej karty sieciowej.

## Podłączenie i diagnostyka

Na karcie C64 włącz RR-Net w sekcji rozszerzeń albo użyj `emulator_control` z akcją `set_expansion` i identyfikatorem `rrnet`. Wybór zapisuje się z kafelkiem. Karta zajmuje gniazdo kartridża i wyklucza kartridż gry, SwiftLink oraz Turbo232. Aktywna karta blokuje zapis i odczyt stanu emulacji.

Widok i odpowiedź MCP pokazują adres aktualnie zapisany przez gościa oraz liczniki. Licznik TX rośnie po przekazaniu kompletnej ramki do przełącznika, nawet gdy nie ma innego portu. RX rośnie po zaakceptowaniu ramki przez kartę. Odrzucenia obejmują pełną kolejkę, filtrowanie i ramki odrzucone przy przełączaniu odbiornika. Reset sprzętowy opróżnia kolejkę i bufory; operacja porządkowa nie zwiększa liczników. Liczniki dotyczą bieżącego obiektu karty. Odłączenie lub przebudowa kończy jego pomiar.

## Clockport i adres MAC

Model udostępnia rejestry MK3 w trybie clockport. Włączenie następuje przez bit 0 pod `$DE01`. Odczyty `$DE0C` i `$DE0D` zwracają dwa ostatnie bajty tożsamości karty. Odczyt `$DE0E` zwraca ich XOR z `$55`, a `$DE0F` zwraca młodszy bajt sumy tych trzech wartości XOR `$AA`. Zapis pod tymi samymi adresami obsługuje nadawanie. Model nie wymaga obrazu EEPROM ani startowego ROM-u. [Mapa pamięci i algorytm wykrywania MK3 producenta](https://wiki.icomp.de/wiki/RR-Net#Detecting_MK3)

Każdy aktywny port na przełączniku otrzymuje osobny 16-bitowy identyfikator. Po resecie kontroler ma emulowany, lokalnie administrowany adres `02:00:00:00:HH:LL`. Sterownik ip65 odczytuje identyfikator MK3 i ustawia własnym zapisem `28:CD:4C:FF:HH:LL`. To lokalna symulacja puli producenta w izolowanej domenie Ethernet. Gość może swobodnie zmienić adres stacji w PacketPage `$0158–$015D`, również na adres zajęty przez inny program. Taki zapis pozostawia stałą tożsamość clockportu. Przebudowa maszyny zachowuje dwa bajty identyfikatora, a odłączenie zwalnia je do ponownego użycia. Kafelek pamięta podłączenie; nowy proces nie odtwarza poprzedniego identyfikatora. [Wykrywanie i programowanie MAC przez ip65](https://github.com/cc65/ip65/blob/25a9c5aa9480ddab0e506108ec7f1ce538165d28/drivers/cs8900a.s)

## Model kontrolera

| Adres IO1 | Funkcja |
|---|---|
| `$DE02/03` | Wskaźnik PacketPage. Bit 15 zwiększa adres o jeden po każdym dostępie do danych. |
| `$DE04/05`, `$DE06/07` | Dane PacketPage, młodszy bajt pod parzystym adresem. |
| `$DE08/09`, `$DE0A/0B` | Słowa danych ramki. Odczyt obejmuje status, długość i dane. Ostatnie słowo ramki o nieparzystej długości uzupełnia zero. |
| `$DE0C/0D`, `$DE0E/0F` | Zapis polecenia i długości nadawania; odczyt identyfikatora MK3. |

* `$0000` zwraca sygnaturę `$630E`. `$0114` obsługuje reset kontrolera. `$0112` steruje odbiorem i nadawaniem. IRQ nie jest podłączone.
* `$0104` wybiera adres indywidualny, broadcast, multicast/IA z filtrem CRC, tryb promiscuous oraz obsługę krótkich ramek. Filtr logiczny jest w `$0150–$0157`. Kontroler odtwarza szczególny przypadek broadcastu z bitem Hashed z tabeli 26. Zdarzenie `$0124` można odebrać bajtami w obu kolejnościach. Ponowny odczyt tej samej połówki kasuje wskazanie; dane i status ramki pozostają dostępne do odczytu lub pominięcia przez `$0102`.
* `$0138` zgłasza gotowość bufora nadawczego lub błąd długości. Dozwolony zakres wynosi 4–1514 bajtów przy generowaniu CRC i 4–1518 z InhibitCRC. Standardowe nadawanie dopełnia ramkę do 60 bajtów. Wewnętrzne łącze przenosi dane bez sprzętowego FCS. Nie symuluje uszkodzeń CRC ani fizycznych kolizji.
* Odbiornik przyjmuje zwykłe ramki 60–1514 bajtów, a ramki krótsze z pełnym adresem docelowym wymagają bitu RuntA. W buforze kontrolera dostępna jest jedna ramka. Każdy port przełącznika ma dodatkową kolejkę FIFO na 64 ramki. Po zapełnieniu odpada nowo przybyła ramka. Przełącznik rozsyła ramkę do innych portów we własnej sieci, a karty stosują filtry adresów. Odłączenie zwalnia kolejkę i odcina stary port od obu kierunków transmisji.

Odnosiliśmy model do karty katalogowej Cirrus Logic DS271F3, szczególnie tabel 25, 26 i 36. Zakres obejmuje tryb 8-bitowego IO obsługiwany przez ip65. Pozostałe rejestry, DMA, czas pracy nadajnika i diagnostyka fizycznego łącza nie są kompletną emulacją CS8900A. [Karta katalogowa CS8900A](https://www.farnell.com/datasheets/88476.pdf)

Porównano VICE w rewizji `1c14612f1f6258f71da78586c2840d97b6605f77`. Plik `clockport-rrnet.c` potwierdza zamianę połówek dekodera IO, `cs8900io.c` deleguje dostęp do kontrolera, a `cs8900.c` rozdziela odczyt zdarzenia RX i bufora oraz zwiększa wskaźnik po dostępie bajtowym. VICE wyłącza broadcast w ścieżce filtra hash. Model stosuje tutaj opis szczególnego przypadku z tabeli 26 Cirrus. Implementację napisano niezależnie. [Dekoder clockport](https://github.com/VICE-Team/svn-mirror/blob/1c14612f1f6258f71da78586c2840d97b6605f77/vice/src/c64/cart/clockport-rrnet.c) · [Dostęp do IO](https://github.com/VICE-Team/svn-mirror/blob/1c14612f1f6258f71da78586c2840d97b6605f77/vice/src/c64/cart/cs8900io.c) · [Kontroler VICE](https://github.com/VICE-Team/svn-mirror/blob/1c14612f1f6258f71da78586c2840d97b6605f77/vice/src/core/cs8900.c)

## Próba oryginalnego stosu ip65

Test `RrNetIp65Tests.TwoStationsResolveArpAndExchangeUnicastUdp` ładuje własny program `udp-probe.s` do RAM obu C64 pod `$2000`. Program jest połączony z oryginalnymi procedurami sterownika, ARP, IP i UDP ip65 z rewizji `25a9c5aa9480ddab0e506108ec7f1ce538165d28`. Kompilacja referencyjna użyła ca65/ld65 V2.19, Git `2fa92f9`; SHA-256 pakietu narzędzi wynosi `f90f804b881862353e22aa640499ade3f091d442cdddd9fdc9410a3d1ccbf468`. Pliki ip65 zachowują własne licencje, m.in. BSD-3-Clause w `cs8900a.s` i MPL-1.1 w `rr-net.s`, `arp.s` i `udp.s`. Repozytorium zawiera nasz kod próby i skrypt, a kompilacja korzysta z lokalnej kopii upstream. [Źródła ip65](https://github.com/cc65/ip65/tree/25a9c5aa9480ddab0e506108ec7f1ce538165d28) · [Narzędzia cc65](https://sourceforge.net/projects/cc65/files/cc65-snapshot-win64.zip/download)

W PowerShell 7 z katalogu repozytorium podstaw lokalne ścieżki do źródeł i narzędzi. Wybierz osobny katalog wynikowy poza repozytorium.

~~~powershell
$probe = 'tests/Emulation/WpfApp4.Emu.Machines.C64.Tests/Devices/RrNetIp65'
$out = Join-Path $env:TEMP 'wpfapp4-ip65-udp'
& "$probe/build.ps1" -Ip65 C:\src\ip65 -Cc65 C:\tools\cc65 -OutputDirectory $out
$env:RRNET_IP65_PROBE = Join-Path $out 'udp-probe.bin'
dotnet test tests/Emulation/WpfApp4.Emu.Machines.C64.Tests --filter 'FullyQualifiedName~RrNet|FullyQualifiedName~VirtualEthernetSwitch'
~~~

W próbie referencyjnej powstał program o SHA-256 `d123241fd03562abc8d67b892ef57bca691b762da06b77504f3ae4b2ad9887e8`. Oba rdzenie spełniły te same oczekiwania. Stacje `192.168.1.1` i `192.168.1.2` użyły odrębnych MAC, rozwiązały adres przez ARP, a potem przesłały żądanie UDP `52 00 FF 01` i odpowiedź `52 00 FF 02` na porcie 100. Sprawdzono cztery bajty w RAM odbiorców, kierunek oraz treść obu datagramów na łączu i liczniki kart względem faktycznych ramek. Test jest pomijany bez zmiennej `RRNET_IP65_PROBE`. Używa syntetycznego programu startowego istniejącej infrastruktury testów i nie wymaga ROM-u Commodore ani sieci hosta.

Wcześniejsza próba jednorazowa tej samej rewizji obejmowała wykrycie sterownika i wysłanie ramki rozgłoszeniowej ze wspólnym domyślnym MAC `00:0E:3A:64:64:64`. SHA-256 obrazu wykrywania wynosił `7d67275118f104983a99085448a3f3f02797665a48db9ea01165a2d813002b5a`, a obrazu próby rozgłoszeniowej `1a09bce9145daae22fcc4f33e33019a4a7a4dde8cf3d6bf1ffb2025b367b8d47`.
