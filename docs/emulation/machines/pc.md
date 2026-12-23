# IBM PC 5150 / XT 5160

**ID:** pc  
**Moduł:** WpfApp4.Modules.Pc  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Intel 8088 (4,77 MHz); 80386DX (20 MHz, Generic PC 386); 80486DX/SX/DX2 (Generic PC 486, default 33 MHz) |
| Wideo | CGA, MDA, Hercules, EGA, VGA (wybór w profilu) |
| Audio | głośnik PC (PIT 8253 + PPI), AdLib (OPL2), Sound Blaster 2.0 i 16, Covox na LPT1 |
| Modele / profile | pc5150-cga, pc5150-mda, pc5150-hercules, pc5150-ega, pc5150-vga, pc5160-cga, pc5160-mda, pc5160-hercules, pc5160-ega, pc5160-vga, pc5170-ega, pc5170-vga, pc386-vga, pc486sx-vga, pc486dx-vga, pc486dx2-vga |
| Formaty nośników | .img, .ima, .dsk, .raw, .iso, .bin, .wav |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

Tryby graficzne EGA, panning, podział obrazu i porównanie z 86Box opisuje [karta EGA](../chips/machines/pc/ega/README.md).

## Uruchomienie

Start zależy od BIOS-u i profilu. GLaBIOS dochodzi do komunikatu braku dysku; test MS-DOS z BIOS-em Bochs jest warunkowy. Boot gościa na 386/486 wymaga weryfikacji.

Profil 5170 pozwala też wybrać lokalnie zbudowany BIOS Atlas286 PB686.
Budowę, licencję i zakres testów opisuje [Atlas286](../pc-at-atlas286.md).

PS/2 Model 25/30 używa 8086 z 16-bitową magistralą procesora. Gniazda
rozszerzeń mają 8 bitów. Rozróżnienie wynika z dokumentacji
[IBM PS/2 Model 30](https://www.infania.net/misc1/techspecs/pdf/30.pdf)
oraz [IBM PS/2 Model 25 Technical Reference](https://www.dosdays.co.uk/computers/IBM%20PS2%20Model%2025/media/PS2_Model_25_Technical_Reference_Jun87.pdf).
Mapowanie XT zachowuje 8088 z magistralą 8-bitową.

## PS/2 Model 25 i 30

Model 25 (8525) ma 8086-2 8 MHz, 512 lub 640 KiB RAM, dwa gniazda ISA 8-bit,
MCGA i stację 3,5″ 720 KiB. Magistrala pamięci ma 16 bitów, a transfery I/O
są dzielone na bajty. Model 30 ma trzy gniazda ISA 8-bit. Profile używają
wspólnego rdzenia 8086, kontrolera dyskietek i [modelu MCGA](../pc-mcga.md).

Klawiatura korzysta z bufora danych portu 60h i IRQ1. Model nie wymaga
potwierdzania przez bit 7 portu 61h. Port 61h steruje głośniczkiem, a 62h
udostępnia stan PIT, koprocesora i dysku. Kolejka kodów i jej opóźnienie są
przybliżone. Brakuje pełnej transmisji szeregowej, poleceń klawiatury,
urządzenia wskazującego i obsługi wyboru układów rejestrem 65h. Odświeżanie RAM
korzysta na sprzęcie z osobnego kanału. Model pomija jego koszt i nie zużywa
kanału DMA 0 przez PIT1.

Domyślny zastępczy GLaBIOS XT używa zgodnościowego modelu portów XT, aby zachować
rozruch. Nie jest BIOS-em PS/2. Własny lokalny ROM można
umieścić jako `roms/ibm-ps2-25/ibm-ps2-25-bios.rom`. Zgodność rozruchu z oryginalnym
BIOS-em wymaga osobnego sprawdzenia. Model dysku stałego pozostaje przybliżony
przez XT-IDE, podczas gdy dokumentacja 8525 opisuje osobny kontroler na 320h.
Modele 50/60 mają MCA i wymagają obsługi POS oraz kart MCA opisanych w
[dokumencie MCA](../pc-ps2-mca.md).

Próba MCP uruchomiła obraz testowy 720 KiB do ekranu MCGA TEST w obu profilach
na zastępczym GLaBIOS. Osobny syntetyczny ROM 64 KiB potwierdził na ścieżce
planarnej obsługę IRQ1 i odczyt portu 60h po wpisaniu klawisza. ROM usunięto
po próbie. Wyniki nie potwierdzają rozruchu oryginalnego BIOS-u IBM.

Źródło sprzętowe [IBM PS/2 Model 25 Technical Reference, czerwiec 1987](https://bitsavers.org/pdf/ibm/pc/ps2/PS2_Model_25_Technical_Reference_Jun87.pdf),
rozdział 1, strony 1-5–1-13 i 1-23–1-25, rozdział 4.

## Czas magistrali PC/XT

Przy włączonej opcji `exacttiming` płyty 5150/5160 przekazują postoje CGA oraz odświeżania DRAM do czasu maszyny. Zbocza kanału 1 PIT wyzwalają transfer DMA kanału 0, jeśli kanał jest odmaskowany. Koszt transferu jest nominalnie równy czterem taktom CPU. Program PIT określa okres odświeżania. Model nie obejmuje arbitrażu HOLD/HLDA.

CGA używa fazy zegara kropki i reguły jednego `hchar`, następnego `lchar` oraz następnego taktu CPU. Przy 4,77 MHz daje to 3–8 taktów w 16 fazach. Opis pomiaru sprzętu zawiera [The CGA wait states](https://www.reenigne.org/blog/the-cga-wait-states/). Model próbuje fazę na granicy instrukcji i uwzględnia wcześniejsze postoje dostępu w tej instrukcji. Nie odtwarza dokładnego momentu każdego cyklu BIU. MDA, EGA i MCGA nie naliczają postojów CGA. Tryb szybki pomija te postoje. AT ma odrębną magistralę.

Testy `PcBusTimingTests` sprawdzają fazy, maskowanie DMA, zmianę dzielnika PIT, inne zegary i migawki. Pomiar Release `PcBusTimingPerformanceTests` przy CGA exact wykazał 17,18 → 19,41 ms na milion odczytów, 0 B. Dla `Advance(6)` 5 mln razy było 155,47 → 157,63 ms, 0 B. Test istniejącego `Advance(6)` 10 mln razy dał 314,3 ms przy 4,77 MHz i 457,5 ms przy 8 MHz, 0 B. Wyniki zależą od obciążenia hosta.

W trybie `exacttiming` AT nalicza również postoje DMA i przybliżony czas
obrotu oraz pozycjonowania dyskietki 1,2 MB i dysku WD1003. Zakres modelu
i wyniki prób INT 13h opisuje [odbiór PC/AT](../pc-at-5170-acceptance.md).

## CGA: zegar i tryby tekstowe

Port 3D8h wybiera zegar znaku 8 lub 16 kropek. CGA ma stały impuls
VSYNC o długości 16 linii. Dla standardowych rejestrów 912 × 262 kropek
i zegara 14,318181 MHz daje to około 59,92 Hz. Odczyt 3DAh korzysta
z VSYNC CRTC. Odczyt bitu pióra świetlnego wskazuje brak naciśnięcia.

Tekst z krótkimi wierszami CRTC jest rysowany według adresu początkowego,
liczby kolumn i wysokości wiersza. Obsługuje to tryb 160 × 100 z blokami
DDh/DEh. Opcjonalny lokalny `roms/ibm-cga/CGA.F08` zawiera 2048 bajtów
czcionki; bez niego podgląd krótkich wierszy rozpoznaje bloki DDh, DEh i DBh.
Nie modelujemy jeszcze zmian rejestrów i palety w trakcie rysowania ramki,
zakłóceń śniegu ani dekodowania sygnału composite.

Testy `PcCgaTests` sprawdzają zegar, VSYNC i raster bloków. W aplikacji
tester CGA wyświetlił wzorce RGBI przez MCP. Profile 5150/5160 domyślnie
włączają opcję `exacttiming`; można ją wyłączyć w konfiguratorze. Oryginalny
8088 MPH w profilu 5150 CGA uzyskał 1640 taktów PIT i zwrócił `FALSE`.
Oczekiwane okno wynosi 1668–1688. W trybie szybkim pomiar wyniósł 1250.
Area 5150 z kopii dyskietki i dysku XT-IDE uruchomiła kod, lecz po
12–40 s obraz pozostał czarny. Bramka obu dem nie została zaliczona.
W T20 poprawiono powtórne pobranie z nieaktualnego adresu podczas przygotowania
BIU. Dla źródła testu CPU z artykułu MartyPC przebieg bez DMA zmienił się
z 7604 na 6199 cykli, wobec 6328 na sprzęcie. Z odświeżaniem wynik wynosi
6554 wobec 6676 cykli. Żądania magistrali ALU, PUSH/POP i LODS uwzględniają
kolejność mikroinstrukcji. Ślad T1 odpowiada sprzętowi do około taktu 1957.
Przy kolejnych PUSH model może pobrać dodatkowy bajt kodu przed zapisem stosu.
Pozostają różnice faz skoków, kolejki i pracy EU. Próba prostej blokady
pobierania przy trzech zajętych miejscach pogorszyła zgodność SST i została wycofana.
Próbka SST 8088 obejmowała 25 000 wektorów. Zgodność wyniosła 76,8%
funkcjonalnie i 41,7% dla liczby cykli, wobec 41,4% przed zmianą. Pełna zgodność T20
i bramka Area 5150 pozostają otwarte.

Kolejny etap T20 uwzględnia zależny od ilorazu czas AAM w 8088. Na tych samych
120 000 wektorów SST zgodność funkcjonalna pozostała 100,0%, taktów wzrosła
z 49,6% do 57,9%, a pełnego śladu z 39,7% do 47,9%. AAM osiągnął 10 000/10 000
zgodnych czasów i 99,5% pełnych śladów. Pozostałe rozbieżności śladu obejmują
ścieżkę dzielenia przez zero. Model 8086 nie został zmieniony w tym etapie.
Pomiar AAM/JMP Release, 250 000 kroków, mediana trzech najlepszych z pięciu,
dał 18,33 → 18,61 ms w trybie szybkim i 114,88 → 111,84 ms w dokładnym,
0 B alokacji. Pozostają rozbieżności pozostałych instrukcji i bramka 8088 MPH.

Kolejny etap T20 planuje odczyt słowa `MOV Gv,Ev` podczas obliczania adresu
i uwzględnia dwa takty zapisu rejestru po transferze. Na tych samych 40 000
wektorach `00`, `01`, `89`, `8B` zgodność funkcjonalna pozostała 100,0%,
czasowa wzrosła z 56,8% do 60,4%, a pełnego śladu z 40,9% do 54,0%.
Dla `8B` zgodność czasu wzrosła z 53,3% do 67,9%, a śladu z 15,6% do 67,9%.
Start z pustą kolejką nadal wykazuje różnice. Weryfikacja obejmuje też odczyt
nieparzystego słowa na obu wariantach magistrali.

Przebieg źródłowy 8088 MPH bez DMA zmienił się z 6199 do 6215 cykli
wobec 6328 na sprzęcie, a z odświeżaniem z 6554 do 6570 wobec 6676.
W aplikacji 8088 MPH podał 1645 taktów PIT wobec poprzednich 1640.
Wynik nadal nie mieści się w oknie 1668–1688. Pomiar MOV/JMP Release,
250 000 kroków, mediana trzech najlepszych z pięciu przebiegów, wyniósł
37,06 → 35,95 ms w trybie szybkim i 84,30 → 85,43 ms w dokładnym,
0 B alokacji. Pomiary czasu hosta zależą od jego obciążenia.

Skoki względne 8088 uwzględniają teraz zakończenie rozpoczętego pobrania,
opróżnienie kolejki i ponowne pobranie z adresu docelowego. W `LOOPcc`
praca EU nad licznikiem i warunkiem może nakładać się na pobieranie przemieszczenia.
Na tych samych 70 000 wektorach SST `74`, `75`, `7C`, `E2`, `E3`, `E9`, `EB`
zgodność taktów wzrosła z 57,0% do 100,0%, a pełnego śladu z 42,7% do 100,0%.
Dodatkowe 20 000 wektorów `E0` i `E1` również uzyskało 100,0% dla funkcji,
taktów i śladu. Wektory `E2` i `E3` nie obejmują odpowiednio niewykonanej
gałęzi `LOOP` i wykonanej gałęzi `JCXZ`.

W przebiegu źródłowym 8088 MPH uzyskano 6239 cykli bez DMA i 6598 z odświeżaniem
wobec sprzętowych 6328 i 6676. Próba aplikacji przez MCP dała 1651 taktów PIT,
`FALSE`, przy oczekiwanym oknie 1668–1688. Pomiar CMP/JZ Release, 250 000 kroków,
mediana trzech najlepszych z pięciu przebiegów, wyniósł 39,59 → 38,23 ms
w trybie szybkim i 65,43 → 74,32 ms w dokładnym, 0 B alokacji. Oczekiwanie na
zakończenie transferu grupuje pozostałe takty. Ślad dokładny obejmuje teraz
także odrzucone pobranie sekwencyjne i pobranie z celu skoku. Ich rejestrowanie
zwiększa koszt skoku wykonanego. Czas hosta wykazuje rozrzut między przebiegami.
Bramka 8088 MPH pozostaje otwarta.

> Kolejny etap T20 planuje odczyt i zapis pamięci dla przesunięć i rotacji
> `D0`/`D1` z licznikiem 1. Ślad SST pokazuje pobranie kodu między odczytem
> a zapisem oraz wcześniejsze żądanie odczytu adresu bezpośredniego. Zmiana
> planowania dotyczy 8088; 8086 zachowuje dotychczasowe taktowanie. Na tych
> samych 60 000 wektorach `D0.0`, `D0.4`, `D0.5`, `D1.0`, `D1.4`, `D1.5`
> zgodność funkcjonalna wynosi 100%, zgodność taktów wzrosła z 35,0% do 66,4%,
> a pełnego śladu z 12,6% do 66,4%. Dla pełnej kolejki zgodność taktów wzrosła
> z 45,4% do 95,4%; start z pustą kolejką pozostaje częściowy (37,4%).
> Próba źródłowa 8088 MPH dała 6271 taktów bez DMA i 6635 z odświeżaniem
> wobec wcześniejszych 6239/6598 oraz sprzętowych 6328/6676. W MCP wynik wzrósł
> z 1651 do 1658 PIT i nadal jest `FALSE` (wymagane 1668–1688). Pozostałe
> rozbieżności obejmują między innymi `GRP1`, `PUSH` i `POP`. Pomiar Release
> `GRP2/JMP`, 250 000 kroków, mediana trzech najlepszych z pięciu przebiegów,
> wyniósł 34,56 → 33,96 ms w trybie szybkim i 91,84 → 93,67 ms w dokładnym,
> 0 B alokacji. Próba 115 000 innych wektorów SST zachowała 100% zgodności
> funkcjonalnej. Pełna zgodność T20 i bramka 8088 MPH pozostają otwarte.

Etap `GRP1` planuje odczyt, pobranie argumentu i zapis operacji ALU dla
8088 na podstawie śladów SST. Na 60 000 wektorach `80`, `81`, `83` zgodność
funkcjonalna pozostała 100%, zgodność taktów wzrosła z 18,0% do 58,3%,
a pełnego śladu z 8,5% do 30,7%. Dla pełnej kolejki zgodność taktów wynosi
75,8%, dla pustej 40,8%. Zachowano wcześniejsze taktowanie 8086.
Na wszystkich 240 000 wektorach 24 wariantów zgodność funkcjonalna wynosi
100%, zgodność taktów 59,8%, a pełnego śladu 13,1%.
Próba źródłowa 8088 MPH nadal daje 6271/6635 cykli bez/z odświeżaniem
wobec sprzętowych 6328/6676, a MCP 1659 PIT i `FALSE`.
Pomiar Release `GRP1/JMP`, 250 000 kroków, mediana trzech najlepszych
z pięciu przebiegów, wyniósł 35,03 → 35,54 ms w trybie szybkim i
92,86 → 112,87 ms w dokładnym, 0 B alokacji. Po połączeniu kolejnych faz EU
pozostały narzut dokładnego trybu obejmuje dodatkowe planowanie zdarzeń magistrali.
Pozostałe rozbieżności wymagają dalszego porównania śladów sprzętowych.

Etap stosu 8088 kończy `PUSH` w chwili ostatniego T3 zapisu i wcześniej
zgłasza odczyt `POP`, uwzględniając odroczony T4 poprzedniego zapisu.
Na 230 000 wektorach SST `PUSH`/`POP` zgodność funkcjonalna, taktów i pełnych
śladów wynosi 100% wobec wcześniejszych 100%/58,7%/58,7%.
W źródłowym 8088 MPH uzyskano 6256/6620 cykli bez/z odświeżaniem wobec
poprzednich 6271/6635 i sprzętowych 6328/6676. W MCP wynik wyniósł 1657 PIT
`FALSE`. Poprzedni nadmiar cykli stosu częściowo kompensował niedobór innych
instrukcji. Bramka 8088 MPH pozostaje otwarta.
Pomiar Release `PUSH/POP/JMP`, 250 000 kroków, mediana trzech najlepszych
z pięciu przebiegów, wyniósł 30,23 → 30,48 ms w trybie szybkim i
74,13 → 71,20 ms w dokładnym, 0 B alokacji.

  Dla rejestrowych `GRP1` 8088 model uwzględnia pobranie kolejnego kodu
  po zakończeniu mikroinstrukcji ALU i transferu T4. Na 60 019 wektorach
  zgodność funkcjonalna, taktów i pełnych śladów wzrosła odpowiednio
  ze 100%/16,7%/16,7% do 100%/100%/100%. Dla całych 240 000 wektorów
  `GRP1` zgodność wynosi 100%/80,6%/33,9%. Formy pamięciowe pozostają
  częściowe. W śladzie 8088 MPH różnica `GRP1` zmalała z −35 do 0 taktów.
  Suma pozostała 6256/6620 cykli bez/z odświeżaniem wobec 6328/6676
  na sprzęcie. Bramka MCP nadal wskazuje 1657 PIT i `FALSE`.
  Pomiar Release `GRP1/JMP`, 250 000 kroków, mediana najlepszych z trzech
    serii po pięć przebiegów, wyniósł 36,37 → 35,31 ms w trybie szybkim
    i 113,09 → 112,38 ms w dokładnym, 0 B alokacji.

  Dla rejestrowych przesunięć `D0`/`D1` 8088 model uwzględnia nakładanie
  mikrooperacji na pobranie ModR/M i oczekiwanie na kolejny kod. Na 15 065
  wektorach rejestrowych zgodność funkcji, taktów i pełnych śladów wynosi
  100%. Cały zestaw 60 000 wektorów daje 100% funkcji i 78,9% taktów oraz
  śladów wobec wcześniejszych 66,4%. Formy pamięciowe pozostają częściowe.
  W 8088 MPH czasy rejestrowych przesunięć odpowiadają śladowi sprzętowemu,
  a formy pamięciowe są krótsze o dwa takty na operację. Suma nadal wynosi
  6256/6620 cykli bez/z odświeżaniem wobec sprzętowych 6328/6676.
  Próba MCP 8088 MPH na profilu 5150 CGA pokazuje 1658 taktów PIT,
  nadal poniżej wymaganego okna 1668–1688.
  Pomiar Release przesunięć rejestrowych i `JMP`, 250 000 kroków, mediana
  trzech serii po pięć przebiegów, wyniósł 33,11 → 30,83 ms w trybie szybkim
  i 65,41 → 69,58 ms w dokładnym, 0 B alokacji.

  Dla bezpośrednich operandów pamięciowych `D0`/`D1` harmonogram uwzględnia
  dostępność przesunięcia adresu w kolejce. Wszystkie 16 takich operacji
  w śladzie 8088 MPH zgadza się czasowo. Na 60 000 wektorach SST zgodność
  taktów i pełnych śladów wzrosła z 78,9% do 81,2%, funkcji pozostała 100%.
  Surowy ślad daje 6288/6656 cykli bez/z odświeżaniem wobec 6328/6676
  sprzętowo. MCP: 1665 taktów PIT, nadal poniżej 1668–1688. Kolejne różnice
  obejmują między innymi `MOV` i `XCHG`. Pełna zgodność 8086 i bramka MPH
  pozostają otwarte. Pomiar Release bezpośrednich przesunięć i `JMP`,
  250 000 kroków, mediana trzech serii po pięć przebiegów, wyniósł
  34,35 → 34,11 ms w trybie szybkim i 108,13 → 111,59 ms w dokładnym,
  0 B alokacji.

  Dla `XCHG` z pamięcią w 8088 model planuje odczyt i zapis z pobraniami
  kodu pomiędzy nimi. Na 20 000 wektorach SST `86`/`87` funkcje pozostają
  zgodne w 100%, zgodność taktów wzrosła z 34,2% do 67,7%, pełnego śladu
  z 11,9% do 67,7%. Różnica `XCHG` w surowym śladzie zmalała z 12 do
  4 cykli. Łącznie 6296/6664 wobec sprzętowych 6328/6676 bez/z odświeżaniem.
  MCP 8088 MPH uzyskał 1667 PIT i nadal nie spełnia okna 1668–1688.
  Pomiar Release `XCHG [BX]`/`JMP`, 250 000 kroków, mediana pięciu serii
  po pięć przebiegów, wyniósł 40,53 → 40,65 ms w trybie szybkim
  i 100,16 → 105,22 ms w dokładnym, 0 B alokacji.

  Dla rejestrowych `MOV` i `TEST` w 8088 model uwzględnia dostępność
  kolejki przed zakończeniem instrukcji. Na 40 000 wektorach `MOV` zgodność
  cykli wzrosła z 49,3% do 61,7%, a pełnych śladów z 27,2% do 39,6%.
  Dla 20 000 wektorów `TEST` wartości wzrosły z 60,0% do 78,4% oraz
  z 54,6% do 73,1%. Funkcje obu grup pozostały zgodne w 100%.
  Ślad 8088 MPH daje 6298/6666 cykli bez/z odświeżaniem wobec sprzętowych
  6328/6676. Próba MCP na 5150 CGA wyświetliła `4.77 MHz 8088: TRUE`.
  Szersza próba 92 plików SST (714 942 wektory) dała 96,0% zgodności funkcji,
  81,6% cykli i 75,3% pełnych śladów. Bazowo zgodne były 574 918 cykle
  i 529 581 śladów, obecnie 583 578 i 538 241. Wszystkie 28 875 różnic
  funkcjonalnych wystąpiło również bazowo, w grupach przesunięć `D2`/`D3`.
  Dodatkowy pomiar wykazał wyłącznie różnicę `OF` dla `CL > 1`.
  Ta flaga jest dla wielobitowych przesunięć i rotacji niezdefiniowana
  w specyfikacji ISA. SST porównuje także jej wartość ze sprzętu.
  Pełna zgodność cykli i śladów pozostaje otwarta. Próba nie potwierdza
  czasów magistrali 8086. Pomiar Release `MOV`/`TEST`/`JMP`, 250 000 kroków,
  mediana pięciu serii po pięć przebiegów, wyniósł 39,67 → 39,94 ms w trybie
  szybkim i 74,22 → 77,60 ms w dokładnym, 0 B alokacji.

  Dla wielobitowych przesunięć i rotacji 8088 model ustala `OF` z ostatniego
  kroku rotacji, a dla `SHR`/`SAR` zeruje tę flagę przy `CL > 1`.
  Regułę rotacji i przesunięć porównano z [MartyPC](https://github.com/dbalsom/martypc/blob/05c0d088e84ad6bbfac9b3f0d051e7eadefd9f44/crates/lib/marty_core/src/cpu_common/alu.rs)
  i [obsługą flag](https://github.com/dbalsom/martypc/blob/05c0d088e84ad6bbfac9b3f0d051e7eadefd9f44/crates/lib/marty_core/src/cpu_808x/alu.rs).
  To zachowanie sprzętowe poza gwarancjami ISA. Na tej samej próbie 714 942
  wektorów SST zgodność funkcjonalna wzrosła z 96,0% do 100%; wyniki cykli
  i śladów pozostały 81,6% i 75,3%. Próba MCP nadal zwraca `8088: TRUE`.
  Testy CPU Release: 335 zaliczonych, 4 pominięte. Dla 8086 zachowano
  dotychczasową obsługę niezdefiniowanej flagi przy `CL > 1`.
  Pomiar Release przesunięć zmiennych i `JMP`, 250 000 kroków, mediana
  sześciu serii po pięć przebiegów, wyniósł 38,65 → 40,17 ms w trybie szybkim
  i 142,76 → 142,39 ms w dokładnym, 0 B alokacji.

  Dla `MOV` z pamięcią w 8088 żądanie zapisu następuje po przekazaniu
  rejestru przez `tmpb` do `M`. Odczyt bajtu korzysta z arbitrażu żądania
  i dwóch kroków przekazania do rejestru, analogicznie do odczytu słowa.
  Podstawą jest [opis mikroprogramu MOV](https://www.reenigne.org/blog/8086-microcode-disassembled/).
  Na 40 000 wektorach `88`–`8B` pełne ślady wzrosły z 24,4/25,1/28,8/80,2%
  do 79,2/78,9/80,4/80,2%. W próbie 714 942 wektorów zgodne są wszystkie
  funkcje, 590 748 cykli (82,6%) i 554 248 pełnych śladów (77,5%).
  MCP 8088 MPH nadal zwraca `TRUE`. CPU Release: 340 zaliczonych, 4 pominięte.
  Funkcje `88`–`8B` sprawdzono też na pełnych wektorach 8086 v1
  [SingleStepTests](https://github.com/SingleStepTests/8086/tree/b5cf1e37482db4f185964bca7804ef3c9d7a4c1f).
  Nowy harmonogram dotyczy 8088. Pomiar Release `MOV` z pamięcią/`JMP`,
  250 000 kroków, mediana sześciu serii po pięć przebiegów, wyniósł
  45,73 → 45,87 ms w trybie szybkim i 87,83 → 95,53 ms w dokładnym, 0 B.
  Dokładny tryb wykonuje dodatkowy arbitraż i zapis śladu magistrali.

  Dla błędu `IDIV` 8088 odczytuje wektor przed zapisami FLAGS i CS, a pierwszy
  bajt procedury pobiera przed zapisem IP. We wszystkich 15 129 faultach
  `F6.7`/`F7.7` ślad obejmuje 61 taktów od pierwszego odczytu wektora do T3
  ostatniego zapisu. Kolejność potwierdza [analiza mikroprogramu przerwań](https://www.righto.com/2023/02/8086-interrupt.html).
  Pełne ślady `F6.7` wzrosły z 1692 do 2657, a `F7.7` z 1610 do 2586
  na 10 000 wektorów każdego opcode. Czas wejścia do obsługi nadal różni się
  zwykle o 1–3 takty, zwłaszcza na granicach kolejki. Dla 8086 pozostaje
  dotychczasowy harmonogram.

  W pamięciowym `GRP1` żądanie zapisu uwzględnia pobrania kodu pomiędzy
  odczytem i zapisem. Pełne ślady `80.0` wzrosły z 2543 do 7888, a `81.0`
  z 3759 do 7874. Liczby zgodnych cykli wyniosły odpowiednio 7888 i 8998.
  Harmonogram jest przybliżeniem faz BIU potwierdzonym na wektorach 8088.
  W próbie 714 942 wektorów zgodne są wszystkie funkcje, 590 748 cykli
  (82,6%) i 571 005 pełnych śladów (79,9%). Próba MCP 8088 MPH nadal
  zwraca `TRUE`. CPU Release ma 345 zaliczonych i 5 pominiętych testów.
  Wybrane pięć plików 8086 v1 obejmuje 10 000 zgodnych przypadków
  funkcjonalnych z maskami flag SST.

  Pomiar Release, 100 000 kroków, mediana dziewięciu serii po pięć przebiegów,
  wykazał dla `IDIV`/`JMP` 13,97 → 14,13 ms w trybie szybkim i 49,98 → 50,75 ms
  w dokładnym. Dla błędu dzielenia tryb dokładny zmienił się z 48,05 na 51,34 ms.
  Dla pamięciowego `GRP1` bajt/słowo wynik dokładny zmienił się z 38,03/44,16
  na 36,14/43,21 ms. Wszystkie pomiary wykazały 0 B alokacji. Dodatkowy koszt
  obsługi błędu wynika z odwzorowania kolejności magistrali.

  Pozostałe prace wymagają osobnych pomiarów cykli i śladów dla obu magistral.
  Obejmują czas wejścia do INT 0, pozostałe pamięciowe ALU i przesunięcia.

  Odczyt [MOO 1.2](https://github.com/dbalsom/moo/blob/main/doc/moo_format_v1.md)
  obejmuje osobny rdzeń 8086 z magistralą 16-bitową.
  Test diagnostyczny `Moo8086_ReportFunctionalAndBusDifferences` przyjmuje
  katalog `v2/minimal/core` i plik `v2/revocation_list.txt` umieszczony
  w tym samym katalogu. Ścieżkę bezwzględną podaje się w
  `WPFAPP_SST8086_MOO`. Opcjonalne `WPFAPP_SST8086_MOO_REPORT` wskazuje
  plik raportu JSON. Wektory i raport należy przechowywać poza repozytorium.
  Test wymaga zgodności funkcji i zapisuje rozbieżności czasu. Jego powodzenie
  nie oznacza zgodności cyklowej.

  Dla [SST 8086 v2](https://github.com/SingleStepTests/8086/tree/b5cf1e37482db4f185964bca7804ef3c9d7a4c1f/v2)
  przebadano 317 plików i 6 870 wektorów. Wszystkie wyniki funkcjonalne są
  zgodne. Wcześniej 11 przypadków `REP` przed `MUL` ujawniało zmianę znaku
  iloczynu, a jeden przypadek `IDIV` alias tablicy wektorów ze stosem.
  Model uwzględnia znak wewnętrzny mnożenia i odczytuje wektor przed zapisem
  stosu. Kolejność potwierdza [analiza mikroprogramu przerwań](https://www.righto.com/2023/02/8086-interrupt.html).

  Ze względu na fazę wejścia 121 przypadków z pustą kolejką wyłączono
  z porównania czasu. Spośród 6 749 pozostałych 752 miało inną liczbę
  taktów. W 418 przypadkach różnił się tylko czas początku transferu T1,
  a w 808 także sekwencja rodzaju lub adresu transferu. Porównanie obejmuje
  CODE/MEMR/MEMW, adresy T1 i BHE dla transferów zgodnych pozycyjnie co do
  rodzaju i adresu. W 23 722 takich transferach BHE było zgodne. Dane magistrali
  i pozostałe fazy nie są jeszcze porównywane. W tych wektorach brak końcowego `QUEU`, więc kolejki
  końcowej nie porównano. Granica śladu SST zaczyna się od pobrania pierwszego
  bajtu z kolejki i kończy przed kolejnym. Rozbieżności mogą wynikać także
  z fazy przygotowania BIU w stanie początkowym.

  Odczyt nieparzystego bajtu wybiera tylko górny bank zgodnie z A0/BHE.
  Poprawiono też czas LAHF oraz obu ścieżek AAA/AAS na podstawie
  [deasemblacji mikrokodu](https://www.reenigne.org/blog/8086-microcode-disassembled/)
  i śladów SST. [Opis Intel 8086](https://datasheets.chipdb.org/Intel/x86/808x/datashts/8086/231455-005.pdf)
  wyjaśnia podział pamięci na banki.

  Harmonogram pamięciowego GRP1 uwzględnia pobrania kodu między odczytem
  a zapisem operandu. [Mikrokod 80–83](https://www.righto.com/2023/07/undocumented-8086-instructions.html)
  wskazuje wspólną ścieżkę z warunkowym zapisem. W tym samym zbiorze MOO
  liczba różnic cykli spadła z 1 222 do 977, a sekwencji T1 z 1 624 do 1 073.
  Wyniki każdego opcode w pełnej próbie 8088 pozostały identyczne.
  Pomiar Release, 100 000 kroków, mediana trzech serii po pięć przebiegów,
  dał dla 8086 ADD 12,97 → 13,35 ms w trybie szybkim i 34,82 → 36,53 ms
  w dokładnym. Dla CMP było to 13,32 → 13,61 i 30,22 → 32,91 ms.
  Wszystkie pomiary wykazały 0 B alokacji. Koszt trybu dokładnego obejmuje
  śledzenie dodatkowych faz BIU.

  [Mikrokod D0–D3](https://www.righto.com/2023/07/undocumented-8086-instructions.html)
  pozwala na pobrania kodu podczas obrotu i pętli CL. Po uwzględnieniu ich
  w harmonogramie 8086 liczba różnic cykli spadła z 977 do 791, a sekwencji
  z 1 073 do 850. Wektor D2 z krótką kolejką po prefiksach wymaga wcześniejszego
  żądania odczytu podczas EAFINISH. Decyzja dla 8086 uwzględnia pobranie
  obu bajtów przesunięcia w trakcie dekodowania. Po poprawce różnic cykli
  pozostało 790. Próba wcześniejszego żądania dla wszystkich instrukcji
  zwiększała liczbę różnic sekwencji T1 o pięć, więc jej nie zastosowano.
  Release, 100 000 kroków, mediana trzech serii po pięć przebiegów, 0 B:
  przesunięcie słowa o 1 w 8086 zmieniło się z 12,62 → 12,66 ms szybko
  i 32,56 → 34,30 ms dokładnie. Dla CL=5 było to 12,60 → 12,79
  i 41,46 → 44,26 ms. Po zmianie EAFINISH osobny pomiar 8086 względem
  poprzedniego wariantu, z trzech uruchomień po trzy serie po pięć przebiegów,
  dał dla przesunięcia o 1 12,85 → 13,35 ms szybko
  i 34,30 → 33,46 ms dokładnie, dla CL=5 12,69 → 13,03 i 44,18 → 43,71 ms.
  Każdy pomiar wykazał 0 B. Pełny raport 8088 pozostał identyczny.

  Dla pamięciowych `INC`/`DEC`/`PUSH` i bliskiego `JMP` z grupy FF
  harmonogram 8086 uwzględnia pobrania kodu przed zapisem oraz zakończenie
  aktywnego transferu przy `SUSP`/`FLUSH`. [Analiza mikrokodu FF](https://www.righto.com/2023/07/undocumented-8086-instructions.html)
  i ślady MOO uzasadniają te fazy. Różnice cykli spadły z 790 do 752,
  sekwencji T1 z 850 do 808, bez nowych rozbieżności w porównywalnych śladach.
  Próba objęcia skoku rejestrowego powodowała pięć regresji związanych z fazą
  początkową BIU, więc pozostawiono jego dotychczasową ścieżkę. Raport 8088
  pozostał identyczny. Release, 100 000 kroków, mediana dziewięciu serii
  po pięć przebiegów, 8086 szybki/dokładny w ms, 0 B alokacji. `INC` 12,61 →
  12,98 / 34,46 → 34,79, `PUSH` 16,33 → 16,39 / 31,27 → 32,22,
  `JMP` 15,56 → 15,74 / 43,41 → 43,51. Dla 8088 tryb dokładny zmienił się
  odpowiednio z 39,78 → 39,06, 37,05 → 36,71 i 47,17 → 47,18 ms.

  Poprzednia próba obejmowała 714 942 wektory 8088. W próbie
  [SST 8088](https://github.com/SingleStepTests/8088/tree/c31d3b082796236f73c30b1b724bb8d3580cd445/v2)
  z przypiętego wydania przebadano 850 000 wektorów. HEAD i zmieniony rdzeń
  uzyskały po 850 000 zgodnych funkcji, 694 333 cykle i 668 047 pełnych śladów.
  Wyniki każdego opcode były identyczne. Manifest SHA256 przechowywano lokalnie
  wraz z wektorami.

  Raport 8088 zapisuje się domyślnie w katalogu tymczasowym procesu.
  Aby porównać przebiegi, ustaw `TEMP` na osobny istniejący katalog i po
  każdym teście skopiuj z niego `sst8088-report/report.json`. Ustaw
  `WPFAPP_SST8088` na katalog wektorów oraz `WPFAPP_SST8088_LIMIT=0`
  dla pełnej próby. Sprawdź datę i liczbę wektorów w zapisanym raporcie.
  Odczyt raportu z innego katalogu tymczasowego może zwrócić stary wynik.

  Pięć rozruchów MCP z resetem po zmianie FF dało `FALSE` (1667 PIT), a potem
  cztery `TRUE` dla 8088 MPH. Po zmianie EAFINISH pięć prób dało `TRUE`.
  Wynik pozostaje
  blisko dolnej granicy 1668–1688. Sam test wyświetla liczbę tylko dla
  niezgodności. Przyczyna rozrzutu fazy wymaga osobnego śladu PIT i DMA.
  Pełna zgodność cykli 8086 i stabilna bramka MPH pozostają otwarte.

  Pomiar Release dla bajtowego `MUL`/`JMP`, 100 000 kroków, mediana
  trzech serii po pięć przebiegów, wyniósł 12,57 → 10,16 ms w trybie szybkim
  i 48,59 → 46,55 ms w dokładnym. Dla `REP MUL` było to 12,86 → 10,57 ms
  i 49,12 → 47,32 ms. Błąd `IDIV`/`JMP` zmienił się z 21,85 → 21,01 ms
  i z 43,88 → 43,37 ms. Wszystkie pomiary wykazały 0 B alokacji.

Źródła [CGA](https://book.martypc.net/display-graphics/cga),
[czasy dostępu CGA](https://www.reenigne.org/blog/the-cga-wait-states/),
[pomiar CPU 8088 MPH](https://martypc.blogspot.com/2023/08/the-8088mph-cpu-test.html),
[analiza magistrali 8088](https://martypc.blogspot.com/2024/02/the-complete-bus-logic-of-intel-8088.html),
[The 8086/8088 Primer](https://stevemorse.org/8086/8086.pdf#page=109)
oraz [listing mikroprogramu 8086](https://nand2mario.github.io/8086_microcode.html).

## Port gier i klawiatura XT

Zapis do 201h uruchamia cztery niezależne impulsy 558. Odczyt zwraca ich
stan w bitach 0–3 i aktywne niskim poziomem przyciski w bitach 4–7.
Nominalny czas według [IBM PC Technical Reference](https://minuszerodegrees.net/manuals/IBM_5150_Technical_Reference_6025005_AUG81.pdf#page=138)
wynosi 24,2 µs + 0,011 µs/Ω, czyli 1124,2 µs przy 100 kΩ. Model odlicza
taktami CPU, zaokrąglając czas w górę. Nie modeluje tolerancji elementów ani
momentu dostępu wewnątrz instrukcji.

Klawiatura 5150/5160 respektuje zegar PB6 i kasowanie zatrzasku PB7 portu
61h. Odczyt 60h zachowuje kod do skasowania, a IRQ1 pojawia się po jego
zatrzaśnięciu. W 5150 PB7 wybiera również przełączniki SW1 na porcie A.
Opis linii zawiera [IBM 5160 Technical Reference](https://minuszerodegrees.net/manuals/IBM_5155_5160_Technical_Reference_6280089_MAR86.pdf#page=50).
Model przekazuje całe kody set 1 z odstępem około 1 ms, bez emulacji
poszczególnych bitów łącza klawiatury.

`PcDeterminismTests` uruchamia dwa niezależne komputery z tym samym
syntetycznym programem i wejściem. Porównuje liczniki taktów i SHA-256
rastra CGA w kolejnych odcinkach po 80 000 taktów, w trybie szybkim i exact.
Program odpytuje 201h i zmienia VRAM. `PcGamePortTests` i `Ppi8255Tests`
sprawdzają granice impulsów, zatrzask, IRQ i odtwarzanie stanu.
W aplikacji przez `emulator_control` sprawdzono profil `pc5150-cga`,
dołączenie `game-joystick`, naciśnięcie i zwolnienie przycisków oraz `VER`
po rozruchu PC DOS 3.30 z kopii dyskietki. Odczyt impulsów sprawdza program
syntetyczny w teście, bez pomiaru sprzętowego.

## IBM 5150 BIOS, Cassette BASIC i przełączniki

Obraz 40 KiB jest mapowany pod F6000h–FFFFFh. Pierwsze 32 KiB obejmuje
Cassette BASIC, a ostatnie 8 KiB BIOS. Sam obraz 8 KiB trafia pod FE000h
i nie zawiera BASIC-a. Test syntetyczny sprawdza granice mapowania oraz wektor
resetu. Lokalnie dostępny GLaBIOS 8 KiB przeszedł rozruch w MCP i uruchomił
program odczytujący porty. Oryginalnego zestawu IBM BIOS/BASIC nie znaleziono,
więc rozruch do Cassette BASIC pozostaje niezweryfikowany.

W 5150 PB7 wybiera SW1 na porcie A. PB2 wybiera na porcie C dolne cztery bity
SW2 lub bit SW2-5. BIOS 10/27/82 oblicza pamięć rozszerzeń w blokach 32 KiB.
Model wyprowadza SW1/SW2 z ustawionej pamięci i wyposażenia. W 5160 wybór
połówki SW1 odbywa się przez PB3. Testy obejmują wartości pamięci, wybór portów
i rozdzielenie zachowania obu płyt.

Źródła obejmują [IBM 5150 Technical Reference, kwiecień 1984](https://www.minuszerodegrees.net/manuals/IBM/IBM_5150_Technical_Reference_6322507_APR84.pdf#page=51)
oraz [ustawienia przełączników 5150](https://www.minuszerodegrees.net/5150/misc/5150_motherboard_switch_settings.htm).

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Intel 8088 (4,77 MHz); 80386DX (20 MHz, Generic PC 386); 80486DX/SX/DX2 (Generic PC 486, default 33 MHz)
- [x] Wideo: CGA, MDA, Hercules, EGA, VGA (wybór w profilu)
- [x] Audio: głośnik PC (PIT 8253 + PPI), AdLib (OPL2), Sound Blaster 2.0, Covox na LPT1
- [x] Modele/profile wymienione w inwentarzu: pc5150-cga, pc5150-mda, pc5150-hercules, pc5150-ega, pc5150-vga, pc5160-cga, pc5160-mda, pc5160-hercules, pc5160-ega, pc5160-vga, pc5170-ega, pc5170-vga, pc386-vga, pc486sx-vga, pc486dx-vga, pc486dx2-vga
- [x] Nośniki wymienione w inwentarzu: .img, .ima, .dsk, .raw, .iso, .bin, .wav

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Zapis stanu obejmuje RAM, PIC, PIT, PPI, DMA, FDC, CGA/MDA/Hercules, XT EGA, XT-IDE, port gier, MCGA, Covox w konfiguracji XT i rejestry CPU; dla XT-IDE wymagany jest ten sam obraz dysku przy odtwarzaniu.
- Pad fizyczny z hosta nie jest podpięty do portu gier w widoku PC; joystick steruje się przez MCP (set_joystick, expansionId game-joystick).
- COM1 z myszą Microsoft, drukarka LPT1 i magnetofon WAV są tylko przez MCP i rozszerzenia (com1, serial-mouse, lpt1-printer, cassette; tape_load/tape_play, printer_save, set_mouse); brak panelu w widoku PC i brak sprawdzenia w działającej aplikacji. Covox i drukarka LPT1 wykluczają się.
- Klawiatura: znaki ASCII wpisywane tekstową ścieżką, F1–F10 i strzałki jako kody set 1 (make/break); lewy Ctrl/Alt współpracują ze skrótami literowymi, a AltGr nadal wpisuje tekst.
- Debugger PC dekoduje instrukcje 8088–80486 i x87 z uwzględnieniem modelu CPU. Bieżący PC używa rozmiaru segmentu kodu i tłumaczenia stronicowania 386/486. Dla pozostałych adresów domyślny rozmiar to 16 bitów; MCP pozwala wybrać 16 lub 32 przez codeBitness. Odczyt RAM jest fizyczny i kończy się na granicy przestrzeni CPU. Breakpointy zachowują IP lub EIP.
- Profile: 5150 i XT 5160 (ten sam rdzeń i BIOS GLaBIOS 8 KB; brak lokalnego XT BIOS). EGA bez option ROM-u: BIOS nie wykrywa karty EGA.
- Reset jest zimnym startem: RAM czyszczony, POST od nowa (brak ciepłego resetu).
- F5/F9 zapisuje CPU, RAM i stan urządzeń dla konfiguracji PC XT, AT, 386 i 486, także profili użytkownika. Migawka obejmuje kolejki ADC, kasetę, COM, LPT i NE2000. Odtworzenie wyłącza zgodę na sieć, odłącza zewnętrzny port szeregowy i plik drukarki. Wymaga zgodnych ROM-ów i zamontowanych obrazów dysków. Zawartość plików hosta pozostaje poza migawką. Zapis czeka na zakończenie polecenia FDC do jednej sekundy emulowanego czasu.
- IBM PC/AT 5170 (pc5170-ega): 80286 przy 6 MHz (opcjonalnie 8 MHz), 2 MiB RAM, EGA na plycie, BIOS 64 KiB tylko lokalnie w roms/ibm-pc-at-5170/. Stacje 1,2 MB i 1,44 MB oraz dysk C: na WD1003 wbudowanym w plyte (insert/eject). Klawiatura przez 8042 (F1-F10 jako kody set 2). Zapis stanu działa dla bazowych pc5170-ega i pc5170-vga z opcjonalnym 80287, AdLib lub Sound Blasterem. COM1, LPT1, port gier i magnetofon niedostepne (odmowa set_expansion). Bez MDA i Hercules dla AT; VGA tylko w profilu pc5170-vga. Breakpointy 386/486 zachowują pełny offset EIP; dla 8086/286 używają IP. Dekoder i zakres odczytu opisano niżej. Zapis i odczyt stanu EGA sprawdzono w aplikacji przez MCP; VGA sprawdzono testami.
- VGA (pc5150-vga, pc5160-vga, pc5170-vga; T14.21): tryby 13h i 12h przez DAC, tekst z VGA9.F16 (8 punktów z 9); brak VESA, 132 kolumn, przerwania pionowego i overscanu; VGABIOS 0.8a LGPL tylko lokalnie w roms/ibm-vga; bez sprawdzenia w działającej aplikacji przez MCP. Zob. docs/emulation/pc-vga.md.
- PS/2 (T15): presety konfiguracji ibm-ps2-25 i ibm-ps2-30 (8086, 8 MHz, MCGA, dyskietka 720 KB), ibm-ps2-30-286, ibm-ps2-50 i ibm-ps2-60 (80286, 10 MHz, VGA planarne, 1,44 MB) stosują się przez konfigurator i MCP (machine_configure load presetId); nie są profilami, więc nie ma ich w models. Własnych BIOS-ów PS/2 nie ma lokalnie: 25 i 30 startują na GLaBIOS XT, 286/50/60 na BIOS-ie AT 5170, czyli bez bajtu modelu i podmodelu (FA/FC) i bez INT 15h AH=C0h. Opcjonalny roms/ibm-ps2-XX/ibm-ps2-XX-bios.rom jest brany, gdy istnieje (sprawdzone tylko na pliku zastępczym z testu).
- MCGA (PS/2 25 i 30, docs/emulation/pc-mcga.md): McgaAdapter z rejestrów Model 25 TR. Na żywo przez MCP sprawdzony tekst z DAC i boot GLaBIOS do "Disk Boot Fail"; tryby graficzne 11h i 13h tylko testami. Option ROM MCGA (tools/mcgabios, GNU as, napisany od nowa, 2 KB: INT 10h AX=0011h i 0013h, AH=0Fh, AH=0Ch/0Dh, reszta do poprzedniego INT 10h) jest tylko lokalny (roms/ibm-mcga/mcgabios-8086.bin, budowany wsl -e sh tools/mcgabios/build.sh); sprawdzony testami sesji (PcMcgaPictureTests) i nie na żywo w aplikacji; brak AH=01h-0Bh i 0Eh w grafice, stron, XOR pikseli, AH=10h i 1Ah, 256-kolorowej palety domyślnej (TR podaje tylko adresy 0-15, rys. 1-51). Czas i geometria z rejestrów 00h-07h (449/525 linii, 400/480 linii obrazu), tabele BIOS rys. 1-49/1-50, IRQ2 pionowego powrotu i obraz 640x480 w trybie 11h są w kodzie (testy); nadal otwarte wobec TR: układ czcionki w bloku i ładowanie czcionki, zegar kropki, monitor monochromatyczny (docs/emulation/pc-mcga.md). MCGA nie ma podglądu w ChipDemos (McgaPictureModes).
- Zegar CPU z konfiguracji: 8 MHz (PS/2 25 i 30, rdzeń XT) i 10 MHz (30-286, 50, 60, rdzeń AT) przy zegarach PIT, UART i FDC liczonych od bazy 4,77 MHz (testy PcClockTests, PcEightMegahertzBootTests, PcAtClockAndSystemPortTests). Planarny kontroler dyskietek AT (rejestr szybkości) daje 720 KB na 25 i 30. 8087 na rdzeniu XT: ESC wykonuje procesor, INT koprocesora trafia przez bramkę NMI portu A0h bit 7, zamkniętą po resecie; 80287 na AT ma IRQ13 i porty F0h/F1h.
- PS/2: MCGA na Model 25/30 można zapisać z resztą skalowanego zegara 8 MHz, jeśli nie ma innego nieobsługiwanego urządzenia. Port 92h (System Control Port A, Model 50 TR rys. 3-25) jest tylko na płytach PS/2 AT (PcAtHardware.SystemControlPortA): A20 i impuls resetu, zatrzask resetu zostaje 1; bit 3 (blokada) kasuje Reset(), bo emulator nie rozróżnia zasilania od przycisku. Brak portów 94h/96h i POS (100h-107h), brak kart MCA (płyty 50 i 60 mają tylko gniazda planarne, zob. docs/emulation/pc-ps2-mca.md).
- Generic PC 386 (T16 etap 2) i 486 (pc486-vga, płyta generic-pc-486): warianty 80486DX/SX/DX2 rozszerzają rdzeń Cpu80386 na AtBus; domyślnie 33 MHz, DX/DX2 mają FPU zintegrowane, SX bez FPU. 386 zachowuje 20 MHz i dotychczasowe zachowanie. Pełny korpus [SingleStepTests 80386EX](https://github.com/SingleStepTests/80386) w trybie rzeczywistym: 1 750 577 zaliczonych, 0 niezgodności; wyłączono 8 113 przypadków nieokreślonego SIB, 9 udokumentowanych errat i 1 odwołany wektor. Sprzętowy korpus 80486 pozostaje niedostępny. Testy Pc486RealBiosTests uruchamiają profile pc386-vga, pc486sx-vga, pc486dx-vga i pc486dx2-vga z lokalnym BIOS-em Bochs, ROM-em VGA i dyskietką freedos-486-diag.img. W konfiguracji testowej stacja A ma 1,44 MB. Test sprawdza prompt FreeDOS i wynik CPUCHK. Brak któregokolwiek pliku powoduje pominięcie testu.
- Debugger rozróżnia instrukcje 286/386/486 i dostępność CPUID. Dla 286 nie wyświetla FS/GS jako dostępnych rejestrów i odrzuca niedozwolone operandy rejestrów segmentowych oraz instrukcji tablic deskryptorów. Testy PcDisassemblerSystemTests sprawdzają również rejestry segmentowe 386 i instrukcje 486.
- ATAPI CD-ROM (T16 etap 3, docs/emulation/atapi-cdrom.md): napęd na drugim kanale IDE (170h, 376h, IRQ 15) tylko na Generic PC 386 i tylko gdy konfiguracja ma cdrom-image na cd0 (profil pc386-vga go nie ma: machine_configure attach cd0 cdrom-image i apply; preset generic-pc-386 ma). Obraz .iso albo surowy .bin MODE1/2352 lub MODE2 forma 1, tylko do odczytu, wymiana przez emulator_media cdrom_insert/cdrom_eject i przycisk w panelu; ten sam plik może być w kilku maszynach (MediaLocks, slot cd0, bez zapisu). Sprawdzone na prawdziwym BIOS-ie Bochs: wykrycie napędu, rozruch El Torito z msdos622.iso do menu MS-DOS 6.22 (test lokalny, pomijany bez ROM-u i obrazu). Brak: DMA (PACKET z bitem DMA kończy się ABRT), audio CD, READ CD, GET CONFIGURATION, wiele sesji i ścieżek, czas operacji. Nie sprawdzone w działającej aplikacji przez MCP, jeśli nie opisano inaczej w docs/import/t16-pc386.md.
- NE2000 (T16 etap 4, docs/emulation/ne2000.md): karta DP8390 na AtBus tylko w Generic PC 386 i tylko gdy konfiguracja ma kartę ne2000 (port 300h-360h i IRQ 3/9/10/11/12 ze zworek, MAC z załącznika lan; preset generic-pc-386 ma ją, profil pc386-vga nie). Backendy (etap 5): net-none (ramki gościa odrzucane), net-hub (wirtualny przełącznik L2 w pamięci między kopiami) i net-slirp (własny SLIRP 10.0.2.0/24, TCP/UDP/ICMP echo na hosta przez HostNetworkGate); hub i SLIRP są kablem donikąd, dopóki użytkownik nie zaznaczy w panelu pola Allow network connections (per kopia, po każdym starcie/resecie wyłączone, MCP tylko czyta consent). Loopback i sieci prywatne zablokowane, odblokowanie tylko ustawieniami Network:AllowLocalTargets/AllowPrivateTargets. Stan tylko do odczytu w polu network odpowiedzi emulator_control (backend, requestedBackend, consent, allowLocalTargets, allowPrivateTargets, host z licznikami i odmowami, port, IRQ, MAC, liczniki ramek). Sprawdzone testami: rejestry, PROM, zdalne DMA bajtami i słowami, pierścień odbiorczy i przepełnienie, filtr adresów, pętla wewnętrzna, IRQ przez kaskadę PIC, REP INSW z 386. Brak: sprawdzenie huba i SLIRP w działającej aplikacji przez MCP i prawdziwym programem gościa (testy: ramki budowane w teście, serwer na pętli), IPv6 i przekierowanie portów (świadomie pominięte), czas operacji, błędy CRC i kolizje, test ze sterownikiem DOS (packet driver) i sprawdzenie w działającej aplikacji przez MCP; zgodność z arkuszem DP8390D sprawdzona z opisu rejestrów, nie z dokumentem. Preset generic-pc-386 startuje w całości: zworki Sound Blastera (port 220h/240h, IRQ 2/3/5/7, DMA 0/1/3) mapują się na AtBus (płyty AT i 386; IRQ 2 = IRQ 9), na płycie XT zostają luką jumpers.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe (16 profili w selektorze; ROM-y pozostają lokalnymi plikami)
- [x] Skanlines i proporcje obrazu — gotowe (wspólny widok stosuje przełącznik skanlinii i DPI bitmapy dla obrazu 4:3)
- [x] Klawiatura i pasek poleceń — gotowe
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Głośniczek PC i RealSound

Bit 0 portu 61h steruje bramką kanału 2 PIT, a bit 1 włącza dane głośniczka.
PCM mono 44,1 kHz powstaje przez całkowanie poziomu OUT2 w czasie. Obejmuje
impulsy trybu 0, przebiegi okresowe i bezpośrednie przełączanie bitu 1.
Tor działa na PC/XT i AT, także bez karty dźwiękowej. Migawka zachowuje
niepełną próbkę i stan filtra, a bufor już wysłanych próbek jest czyszczony.

Filtr sprzężenia zmiennego jest przybliżony. Model nie odwzorowuje mechaniki
głośnika ani analogowego toru wzmacniacza. Całkowanie prostokątne nie usuwa
całego aliasingu. Zapis portu jest umieszczany na granicy synchronizacji CPU
z urządzeniami. Źródła obejmują [Intel 8253](https://datasheet.lcsc.com/datasheet/pdf/8183a3872317c3c0684882d5099c342c.pdf?productCode=C3231603),
[IBM PC/AT Technical Reference](https://bitsavers.trailing-edge.com/pdf/ibm/pc/at/1502494_PC_AT_Technical_Reference_Mar84.pdf)
oraz [model 86Box 7.0](https://github.com/86Box/86Box/blob/b3c6cbd257d996c703d42771e6b968595536e399/src/sound/snd_speaker.c)
(filtr 120 Hz).

Testy `PcSpeakerSoundTests` i `PcSpeakerBusTests` obejmują impulsy, bit danych,
podział taktów, reset i odtwarzanie. Próba MCP nagrała WAV z programu PWM
na 5150 i 5170. Debugger zatrzymał oba programy w pętli rozruchowej pod
CS:IP w zakresie `0000:7C1C–7C23`. W pomiarze Release `Advance(6)` 10 mln razy PC uzyskał
334,8 → 284,4 ms przy 4,77 MHz i 451,2 → 411,5 ms przy 8 MHz. AT przy 5 mln
wywołań uzyskał 417,2 → 454,9 ms (6 MHz), 339,1 → 369,7 ms (10 MHz)
i 402,3 → 453,0 ms (10 MHz z COM1). Wszystkie pomiary wykazały 0 B alokacji.

## Sound Blaster 16

Karta SB16 jest dostępna na płytach z ISA 16-bit. Zworki wybierają port 220h lub 240h, IRQ oraz osobne kanały DMA dla próbek 8- i 16-bitowych. DSP obsługuje transfery pojedyncze i auto-init, odtwarzanie i nagrywanie PCM ze znakiem i bez znaku oraz potwierdzanie przerwań obu szerokości. Kanały stereo są sumowane do wyjścia mono. Polecenia ADPCM 2-, 2,6- i 4-bitowe działają również w modelu SB 2.0. Dekoder ADPCM jest przybliżeniem na podstawie publicznego opisu formatu.

Synteza FM pozostaje w modelu OPL2. OPL3, pełny mikser analogowy i interfejs MPU-401 nie są emulowane. Opis poleceń DSP pochodzi z [podręcznika programowania Sound Blaster](https://ardent-tool.com/sound/Dev_Kit_SB_Series_Hardware_Programming_Ref_DSA0085515.pdf), a algorytm ADPCM z [opisu Creative 8 bits ADPCM](https://wiki.multimedia.cx/index.php/Creative_8_bits_ADPCM).

## Sound Blaster 2.0

DSP zgłasza wersję 2.01 przez E1h. Polecenia 40h i 48h ustawiają tempo i długość bloku, 1Ch uruchamia odtwarzanie auto-init, a DAh kończy je po bieżącym bloku. D3h wycisza wyjście przy działającym DMA i przerwaniach, D1h przywraca dźwięk. Reset portem bazowym + 6 zatrzymuje transfer i czyści kolejkę; po zwolnieniu DSP zwraca AAh. Domyślna długość auto-init wynosi 32 768 bajtów.

Testy obejmują DMA kanału 1, IRQ 5 i 7, potwierdzanie IRQ, zatrzymanie auto-init i odtworzenie migawki. Porównano zachowanie z [86Box](https://github.com/86Box/86Box/blob/b3c6cbd257d996c703d42771e6b968595536e399/src/sound/snd_sb_dsp.c). Czas resetu i tempo DSP są przybliżone, a wyjście korzysta z programowego filtra i resamplingu. Próba MCP `sb.dsp-dma` zaliczyła 20 kontroli.

## Wspólny miks PCM

PC i AT mieszają głośniczek, FM oraz dostępny Covox lub DSP na wspólnej osi
czasu 44,1 kHz. Miks sumuje próbki przed ograniczeniem amplitudy. AT z FM
czeka na około 100 ms danych; bez FM i na PC bufor nie ma początkowej zwłoki.
Różnica jednej próbki wynikająca z zaokrąglania zegarów może zostać wyrównana
przez przytrzymanie ostatniej próbki i pominięcie spóźnionej próbki przy kolejnym
odczycie. Większy niedobór opróżnia dostępne wspólne próbki i wymaga ponownego
zapełnienia. Reset i odtworzenie migawki zerują stan miksera.

Wyjście WinMM domyślnie używa czterech buforów po 20 ms. Długość bufora można
ustawić w zakresie 10–100 ms. To pojemność kolejki wyjściowej, bez gwarancji
opóźnienia urządzenia lub systemu operacyjnego.

`PcmMixerTests` sprawdza sumowanie, granicę próbki i niedobór.
`PcAudioContinuityTests` obejmuje 500 kolejnych porcji po 10 ms z trzema
źródłami, odtworzenie migawki oraz pracę urządzeń podczas HLT na AT.
Próba MCP na 5170 w trybie exact nagrała 353 682 ramki WAV w 8,020 s, RMS 5923,4
i 1000,2 Hz dla sygnału PIT 1 kHz. Pomiar Release 100 × 60 000 taktów i odczyt
441 próbek na porcję dał 44,81 ms (najlepszy z pięciu przebiegów), 0 B alokacji
i 0 niedoborów. Wynik zależy od hosta. Nagranie MCP sprawdza tor danych i nie
mierzy opóźnienia fizycznego wyjścia audio ani zachowania pod obciążeniem hosta.

## Obrazy dysków i geometria

Stacja obsługuje obrazy 160, 180, 320, 360, 720, 1200 i 1440 KiB. Rozruch
zależy od BIOS-u i zgodnego kontrolera. DOS 3.30 obsługuje format 1440 KiB
oraz FAT16 z ograniczeniami rozmiaru partycji tej wersji. Obraz katalogu
hosta ma system plików FAT16 i służy do wymiany plików, bez rozruchu.

Przy otwarciu surowego dysku emulator porównuje rozmiar i wpisy MBR z geometrią
CHS. Jeżeli adresy partycji wskazują zgodną translację obejmującą cały obraz,
może wybrać ją zamiast domyślnej. Niepełny cylinder lub niespójny wpis partycji
powoduje ostrzeżenie w stanie maszyny i polu `geometryWarning` narzędzia MCP.
Adresy CHS zerowe i nasycone nie służą do wyznaczania geometrii. Obraz nie jest
automatycznie naprawiany. Obraz o rozmiarze niepodzielnym przez 512 B jest odrzucany.

Testy obejmują zapis i odczyt ostatniego sektora każdego formatu oraz walidację
syntetycznych MBR. Lokalna próba rozruchu objęła PC DOS 3.30 i FreeDOS.
Oryginalny MS-DOS 3.30 nie był dostępny do osobnej weryfikacji. Próba MCP
potwierdziła przekazanie obu ostrzeżeń dla niespójnego obrazu.

Źródła formatu DOS i MBR: [IBM DOS 3.30 Reference](https://www.minuszerodegrees.net/manuals/IBM/IBM%20DOS%20Version%203.30%20-%20Reference%20-%20First%20Edition%20APR87.pdf),
[opis tablicy partycji](https://wiki.osdev.org/Partition_Table).

## Powiązane materiały

- [Odbiór PC/AT 5170](../pc-at-5170-acceptance.md)

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [pc-default-media](../pc-default-media.md)
- [pc-mcga](../pc-mcga.md)
- [pc-ps2-mca](../pc-ps2-mca.md)
- [pc-vga](../pc-vga.md)
- [atapi-cdrom](../atapi-cdrom.md)

