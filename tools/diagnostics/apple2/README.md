# Pomiar sygnału HGR Apple II

Generator tworzy listing Applesoft BASIC i przewidywane próbki aktywnego obrazu. Wzorzec zawiera czerń, biel, naprzemienne bity, przesunięcie bitu 7 i przejścia między fazami.

```powershell
python tools/diagnostics/apple2/ntsc_capture.py generate C:\\captures\\apple2
```

Wprowadź `NTSC-PATTERN.bas` w Applesoft BASIC i uruchom program. Po zakończeniu zachowaj obraz i oznaczenie modelu, rewizji, monitora oraz ustawień. Program korzysta z pierwszej strony HGR i nadpisuje jej zawartość.

Do porównania sygnału kompozytowego zapisz próbki aktywnej części każdej linii jako CSV z nagłówkiem `line,sample,level`. Numery linii 0–191 i próbek 0–559 zaczynają się od zera. Próbkuj z częstotliwością 14,31818 MHz, synchronizując początek linii z synchronizacją poziomą i fazę z burstem. Pomijaj wygaszanie i burst. `level` może być napięciem w woltach. Zachowaj też surowy zapis i parametry oscyloskopu.

```powershell
python tools/diagnostics/apple2/ntsc_capture.py compare C:\\captures\\apple2\\measured.csv
```

Porównanie dopasowuje wzmocnienie i offset oraz sprawdza przesunięcia od −4 do 4 próbek. RMS dotyczy aktywnego sygnału. Nie mierzy odpowiedzi filtru monitora. Do jej kalibracji potrzebny jest również zsynchronizowany zapis wyjścia konkretnego odbiornika. `expected.csv` opisuje model cyfrowy HGR i nie stanowi pomiaru sprzętowego.

Model fazy i opóźnienia bitu 7 opisuje [The Apple II Circuit Description](https://www.applefritter.com/files/2023/10/26/W.%20Gayler%20-%20The%20Apple%20II%20Circuit%20Description.pdf#page=131).

## Pomiar synchronizacji

Zapisz ciągły przebieg kompozytowy obejmujący co najmniej trzy ramki jako
CSV `time,level`. Czas podaj w sekundach, poziom w jednostkach oscyloskopu.
Zachowaj synchronizację pionową i poziomą. Próg ustaw pomiędzy poziomem
synchronizacji a czernią, na przykład dla progu 0,25 V

```powershell
python tools/diagnostics/apple2/ntsc_capture.py sync capture.csv --threshold 0.25
```

Narzędzie mierzy okres linii, szerokość impulsu poziomego i liczbę linii
między grupami impulsów pionowych. Porównuje okres z zegarem 14,31818 MHz
i 910 taktami na linię. [Opis układu](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/hardware/machines/The%20Apple%20II%20Circuit%20Description.pdf)
podaje 262 linie i cztery linie synchronizacji pionowej. Szum przy progu
może tworzyć dodatkowe zbocza. Sprawdź przebieg źródłowy przed interpretacją.

## Dopasowanie filtru odbiornika

Zapisz z wyjścia odbiornika próbki chrominancji jako CSV `line,pixel,i,q`. Wymagane są 192 linie po 280 pikseli, numerowane od zera. Osie I/Q muszą być zgodne z fazą burstu używaną przez dekoder. Zachowaj też pomiar odpowiedzi odbiornika i ustawienia toru pomiarowego.

```powershell
python tools/diagnostics/apple2/ntsc_capture.py fit-receiver C:\\captures\\apple2\\receiver.csv
```

Narzędzie porównuje symetryczne filtry dwumianowe rzędów 2–20, dopasowując osobno wzmocnienie i offset obu osi. Podaje rząd o najmniejszym błędzie RMS i jego częstotliwość −3 dB. Model dekodera używa obecnie rzędu 11 (12 współczynników), z przesunięciem o pół piksela wynikającym z położenia próbek. Dopasowanie zachowuje to samo wyrównanie. Wynik wymaga sprawdzenia na rzeczywistym odbiorniku, szczególnie gdy jego odpowiedź jest niesymetryczna.

Testy narzędzia uruchamia `python -B -m unittest discover -s tools/diagnostics/apple2`. Test z ROM-em Apple II Plus sprawdza listing w emulatorze.

## Silentype

Model odczytu interfejsu udostępnia zegar i dane szeregowe przez D6/D7 po
wybraniu A1. D7 zależy od bitu 8 zatrzasku równoległego. Opis dekodowania
pochodzi z [analizy interfejsu](https://forums.bannister.org/ubbthreads.php?Number=119517&ubb=showflat).
Model ogranicza też czas grzania do około 10 ms zgodnie z
[relacją Andy’ego Hertzfelda](https://www.folklore.org/What_Hath_Woz_Wrought.html).
Przebieg elektryczny i parametry cieplne wymagają pomiaru sprzętowego.

Na rzeczywistym sprzęcie wprowadź `SILENTYPE-PATTERN.bas` w Applesoft BASIC. Z kartą Silentype w slocie 1 wybierz `PR#1` i wykonaj `RUN`. Zachowaj wydruk i zanotuj papier, ustawienia oraz model drukarki. Eksperymentalny model emulatora nie eksportuje stron przez UI/MCP.

Zeskanuj wydruk bez automatycznego kontrastu. Przeskaluj oba obrazy do 60 dpi, wyrównaj początek strony i zapisz jako 8-bitowe PGM. Narzędzie porównuje gęstość optyczną, szukając przesunięcia do czterech pikseli w obu osiach.

```powershell
python tools/diagnostics/apple2/silentype_compare.py model.pgm scan.pgm
```

Wynik podaje przesunięcie, wzmocnienie, offset i RMS. Skan wymaga osobnego sprawdzenia skali, geometrii i charakterystyki skanera. Parametry grzania pozostają przybliżone do czasu pomiaru sprzętowego.
