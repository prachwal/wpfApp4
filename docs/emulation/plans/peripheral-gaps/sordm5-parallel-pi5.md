# Sord M5 — interfejs PI-5

## Stan

Mapa PI-5 pozostaje niepotwierdzona. MAME opisuje PPI FD-5, którego transmisję dwukierunkową sprawdzono lokalnie. Opis sprzętu potwierdza, że PI-5 łączy FD-5 z komputerem.

## Zakres

PI-5 jest osobnym rozszerzeniem równoległym. Obecny port drukarki 0x40 i strobe 0x50 nie dowodzi emulacji PI-5.

## Pliki i implementacja

Obszar zmian: SordM5Bus.cs; Modules.SordM5.

MAME `m5.cpp` opisuje PPI FD-5 i mapowanie hosta 0x70–0x73. To połączenie nie potwierdza pełnej mapy PI-5. `SordFd5.HostRead` / `HostWrite` obsługują obecnie połączenie z napędem.

[Indeks schematów Sord](https://dlabi.cz/en/schematka-k-sord-m5/) wskazuje schemat FD-5 i Serial IO. W indeksie nie znaleziono osobnego schematu oryginalnego PI-5.

- [ ] Zdobyć schemat PI-5 i ustalić, czy to ta sama ścieżka PPI co FD-5. Zweryfikować funkcje PC0–PC7 i dekodowanie portów przed zmianą.
- [x] Wydzielono `SordPi5` z FD-5. PI-5 działa samodzielnie na 0x70–0x73, bez zmian mapy SI-5.
- [x] Testy sprawdzają wymianę danych w obu kierunkach, STB, ACK, IBF, OBF, zachowanie PI-5 po odłączeniu FD-5 i odtworzenie stanu. MCP potwierdza podłączenie obu urządzeń i ochronę zależności.
- [x] Test trybu 2 sprawdza jednoczesne dane w obu kierunkach i odtworzenie stanu. Odpowiedź urządzenia zachowuje osobny zatrzask wejściowy 8255.
- [x] `fd5_com_r` w MAME łączy PB0–PB3 operacją OR w bit DEV i przenosi PB7 do bitu RTY. Test `DeviceSelectStatusCombinesAllFourPortBBits` obejmuje każdą linię.
- [x] Test kierunku portu B obejmuje zapis do wejścia, zmianę trybu, NMI i odtworzenie stanu. Status wejściowego portu B odpowiada `pb_r()` w MAME.
- [x] Ślad BASIC-F i FD-5 wykazał zgubienie bajtu `0B` z odpowiedzi następującej po bajcie hosta `93`. Odczyt portu `72h` próbkował pola statusu, ale zmieniał też stan linii PC4 i PC6. Po poprawce odczyt zachowuje poziomy raportowane przez FD-5, a zbocza STB i ACK powstają podczas transferu. Test `ReadingStatusPreservesTheNextStrobeAndAck` odtwarza tę kolejność.

## Odbiór

- [x] Test resetu obejmuje oczekujące transfery i zachowanie współdzielonego PPI. MCP potwierdził odmowę odłączenia PI-5 przy podłączonym FD-5 i dalszą dostępność PI-5 po odłączeniu napędu.
- [x] Kierunek portu B, ACK i STB mają testy regresji. Lokalny ślad oryginalnych ROM-ów potwierdza wymianę w obu kierunkach.
- [x] MCP na obu pojemnościach potwierdził ACK bajtu `55`, jego echo w zatrzasku wejściowym i zachowanie stanu PPI po odtworzeniu. Próba z oryginalnymi ROM-ami dochodzi do włączenia silnika napędu na obu pojemnościach.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)
- [Opis konfiguracji PI-5 i FD-5](https://dexovo.cz/bytefest-2014-prednaska.php)
- [Lista elementów PI-5 i FD-5](https://www.8bity.cz/files/Sord/Sord-Amstrad_602_1988_4.pdf#page=13) podaje 8255 i 74LS00. Pełny schemat PI-5 pozostaje niepotwierdzony.

