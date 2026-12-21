# PI-5 — netlista i wektory trybu 2

`scripts/pi5-nets.csv` jest pustym szablonem pomiarowym. Nazwy `8255.PA0` itd. oznaczają funkcje logiczne układu, bez przypisania numerów wyprowadzeń lub ścieżek PCB. Wszystkie połączenia mają stan `unknown`. Nieznany pin nie oznacza rozłączonego pinu.

Wypełniając CSV, podaj identyfikator sieci, endpoint, źródło i poziom pewności. `confirmed` wymaga udokumentowanego pomiaru lub jednoznacznego źródła, `inferred` oznacza hipotezę. Ciągłość mierzyć na urządzeniu odłączonym od zasilania. Do źródła dołączyć rewizję PCB i odniesienie do zdjęcia lub pomiaru.

```text
python scripts/pi5_netlist.py scripts/pi5-nets.csv --dot <nowy-plik.dot>
python scripts/pi5_mode2_vectors.py
python scripts/test_pi5_diagnostics.py
python scripts/check-pi5-mode2-csharp.py
```

Walidator wykrywa sprzeczne potwierdzone sieci dla jednego endpointu. DOT wyróżnia hipotezy linią przerywaną. Raport wymienia niepotwierdzone endpointy. Plik DOT musi być nowy. Do renderowania można użyć lokalnego Graphviz.

Wektory wynikają z [dokumentacji Intel 8255A](https://bitsavers.trailing-edge.com/components/intel/_dataBooks/1979_Intel_Peripheral_Design_Handbook.pdf#page=77). PC4/PC6 to logiczne wejścia STB#/ACK# układu, PC5 to IBF, PC7 to OBF#, PC3 to INTR. BSR PC4 i PC6 steruje odpowiednimi zezwoleniami przerwania. To przypisania układu 8255, które nie potwierdzają połączeń PI-5.

Wektory obejmują reset, zmianę trybu, oba kierunki, brak ACK, podwójny STB, BSR oraz zapis i odtworzenie. Ślad zawiera stronę, port, kierunek, bajt, poziomy handshake i numer kroku `cycle`. Numery porządkują zdarzenia syntetyczne. Nie są czasem zmierzonym na sprzęcie. `--wiring` przyjmuje JSON z mapowaniem `stb` i `ack` na `port`, `bit`, `active_low`. Domyślne mapowanie opisuje logiczne piny 8255. Porównanie C# używa tego mapowania.

Test porównawczy sprawdza model współdzielonego 8255. Nie ustala dekodowania adresów, inwersji ani połączeń płytki PI-5. Do odbioru elektrycznego nadal potrzebne są zdjęcia obu stron płytki z rewizją, orientacją układów i złączy, pomiary ciągłości oraz ślad I/O obu stron z czasami.
