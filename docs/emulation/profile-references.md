# Odniesienia wydajności PC

Katalog [pc.json](../../machines/references/pc.json) zawiera źródła, jednostki i
klasy pewności dla trzech profili. Wyniki historyczne dotyczą wskazanych wersji
i kompilatorów. Wiersze Dhrystone 1.x w źródle nie są pomiarami 2.1.
Wartości DHRY8/DHRY2 2.1 obliczono z liczby przebiegów i taktów BIOS-u
z lokalnych prób T10 w trybie fast. Są obserwacjami emulatora i nie stanowią
niezależnego odniesienia sprzętowego. Brak danych oznacza klasa `unavailable`.

TOPBENCH pochodzi z publicznego zestawienia zgłoszeń, a identyfikatory wpisów
podano w katalogu. Landmark podaje wydajność w skali równoważnej AT. Wartość
6 dla AT jest definicją skali. SST zawiera wektory instrukcji, bez wyniku
wydajności całej maszyny. Źródła i ograniczenia są przypisane do wpisów.

## Porównanie z zewnętrznym emulatorem

Skrypt porównuje raporty [weryfikatora](profile-verification.md) z wynikiem
niezależnego przebiegu. Plik wyroczni ma pola `oracle`, `version` i `reports`
z listą raportów w formacie weryfikatora. Nazwy profili i benchmarków muszą
się zgadzać. Różnice konfiguracji, trybu lub skrótów ROM-ów i dyskietki dają
`inconclusive`. Historyczne wpisy katalogu są kontekstem i nie są używane
do automatycznego zaliczenia.

```powershell
python tools/profile-verify/compare_references.py --report local.json --oracle-report oracle.json
```

Wynik poza zakresem poszerzonym o tolerancję daje `fail`. Zakres o szerokości
względnej przekraczającej tolerancję daje `inconclusive` dla wartości
mieszczącej się w poszerzonym zakresie. W pozostałych przypadkach wynik
to `pass`. Domyślna tolerancja wynosi 5%, a szerokość względną liczymy
względem środka zakresu. Kod wyjścia 1 oznacza brak pełnego zaliczenia,
kod 2 oznacza błędne dane.

## 86Box

Adapter korzysta z [gniazda automatyzacji](https://86box.readthedocs.io/en/latest/dev/automation.html).
Wymaga własnego builda 86Box z `AUTOMATION=ON`, osobnej maszyny i lokalnie
dozwolonych ROM-ów. Oficjalne buildy mogą nie zawierać tej funkcji.
Uruchom dedykowaną maszynę z `--automation tcp:7086 --automation-hold` i
lokalnym plikiem tokenu. Ustaw ten sam obraz dyskietki i ROM-y co w próbie
weryfikatora. Plik `expected-info.json` zawiera dokładne wartości pól
`machine` i `cpu` zwracanych przez `info` oraz opcjonalne dalsze pola.
Sprawdź też zegar i ustawienia maszyny w 86Box. Adapter sprawdza zamontowaną
dyskietkę i bajty ROM-u w pamięci, następnie wpisuje polecenia w DOS.

```powershell
python tools/profile-verify/compare_references.py --report local.json --oracle-command python tools/profile-verify/oracle_86box.py --port 7086 --token-file local.token --profile ibm-pc-5170 --report local.json --assets local-assets.json --expected-info expected-info.json
```

Raport lokalny powinien obejmować jeden profil. Adapter pozostawia maszynę
wstrzymaną na ekranie wyniku. Nie używaj go z sesją zawierającą niezapisane
dane. Tryb taktowania w raporcie określa ustawienie lokalnego weryfikatora.
Porównanie nie dowodzi zgodności cykl po cyklu. Testy adaptera używają
symulowanych odpowiedzi protokołu. MartyPC jest źródłem metodologii walidacji SST.
Inny emulator może dostarczyć ten sam format JSON przez `--oracle-command`.
Kod źródłowy emulatorów zewnętrznych nie jest kopiowany.

Próba rzeczywista użyła 86Box 7.0 z commitu
`b3c6cbd257d996c703d42771e6b968595536e399`, zbudowanego w kontenerze
w trybie Release z `AUTOMATION=ON`. Dla IBM AT 80286/6 MHz adapter
połączył się z VM i potwierdził identyczne bajty BIOS-u, EGA i obrazu
dyskietki. Maszyna z kartą ISA zgłosiła podczas POST 2048 KB
(`info.mem_kb=512` opisuje pamięć bazową). Napęd 5,25″ 1,2 MB
(`525_2hd`) i wewnętrzny kontroler AT zostały skonfigurowane zgodnie
z upstream. Ponowne zamontowanie kopii przez `fdd load` i reset dały
ten sam wynik. BIOS przeszedł do BASIC C1.10 zamiast DOS, a status FDC
w BIOS Data Area zaczynał się od `40 01` (przerwana operacja,
brak znacznika adresowego). Adapter zakończył się komunikatem
`86Box guest did not reach the expected screen within the emulated time budget.`
W tej próbie nie uzyskano pomiarów. Lokalny ślad znajduje się w
`artifacts/at286-luna-work/86box-retry-result.log`.

## Ponowienie dla IBM AT

W 86Box 7.0 z powyższego commitu brak kontrolera dysku twardego powodował,
że BIOS 10JAN84 pozostawał w starszej ścieżce obsługi stacji. Wybierał 250 kb/s
dla dyskietki 1,2 MB. Bezpośredni odczyt sektora przy 500 kb/s działał.
CMOS zawierał `10h=20h`, a geometria dysku wynosiła 80 × 2 × 15 × 512.
Wyłączenie `check_bpb` nie zmieniło wyniku. Dodanie kontrolera WD1003
w sekcji `[Storage controllers]` jako `hdc_1=st506_at` umożliwiło BIOS-owi
wykrycie kontrolera i rozruch FreeDOS. Stacja pozostała `525_2hd`
o nominalnych 360 obr./min. Kontroler nie wymagał podłączenia dysku twardego.
Konfiguracja obejmowała 512 KB pamięci bazowej i 1536 KB rozszerzenia ISA.

Pomiar porównawczy wykonano na tych samych lokalnych bajtach BIOS-u, EGA
i dyskietki. Ich SHA-256 to odpowiednio
`74E7B36B4EC0ADC5AC3277A887579996C1D2AA755B9892EF3AFE7485C10CE04F`,
`BF1583DD387D6E078AB3F5039BCB3F7020A66A63D5F0E57039883C5081DBBF9C` i
`265EB56BA3A7432D9799B60E07DA9257CCAB7FA66A20E9CC3C9718D950ABBD2D`.
Adapter potwierdził bajty ROM i zamontowaną dyskietkę. Landmark 2.00
rysuje pasek przy wyniku Video w 86Box, więc wzorzec zakończenia dla tej
próby miał postać `Video\s*:[^0-9]*[0-9]+\.[0-9]+\s*chr/ms`.
Do porównania użyto pola `CPU Clock`, a nie wartości z wykresu CPU.

| Pomiar | Lokalny fast | 86Box | Werdykt przy 5% |
| --- | ---: | ---: | --- |
| Dhrystone 2.1, Dhrystones/s | 1821,1 | 1671,8 | fail, +8,93% |
| Landmark 2.00, CPU Clock MHz | 6,177 | 6,083 | pass, +1,55% |

Łączny werdykt porównania to `fail`. Nie jest to dowód zgodności cyklowej.
Lokalne raporty i ślad diagnostyczny pozostają w
`artifacts/at286-luna-work/rev57/`, w szczególności `oracle-result.json`
i `comparison.json`. Materiały ROM nie są częścią repozytorium.
