# ZX Interface 1 + ZX Microdrive — projekt

Status: **etapy 0–2 zrobione, zapis stanu natywnego dostępny**. Interface 1 z jednym napędem czyta i zapisuje na 16K, 48K, Spectrum+ i 128K (`FORMAT`, `SAVE`, `ERASE`). UI i MCP obsługują jeden napęd. Pozostałe napędy i +2 to etap 3. Wzorzec zachowania: emulator Fuse 1.6.0 (`if1.c`, `z80_ops.c`).
Fuse jest na licencji GPL: odtwarzamy zachowanie własnym kodem, nie kopiujemy źródeł.

Legenda pewności: **[F]** kod Fuse / libspectrum, **[W]** Sinclair Wiki lub World of Spectrum, **[D]** decyzja projektowa,
**[?]** niepotwierdzone w żadnym przeczytanym źródle.

## 1. ROM Interface 1

| Wersja | Nazwa | Rozmiar | CRC-32 | SHA-1 |
|---|---|---|---|---|
| v1 | `if1-1.rom` | 8192 B | `e72a12ae` | `4ffd9ed9c00cdc6f92ce69fdd8b618ef1203f48e` |
| v2 | `if1-2.rom` | 8192 B | `bb66dd1e` | `5cfb6bca4177c45fefd571734576b55e3a127c08` |

- Sumy: Sinclair Wiki, „ROM images” **[W]**.
- **Oba pliki są lokalnie** w `roms/zxspectrum/` (pobrane 28.11.2026 na polecenie użytkownika z
  `github.com/Abdess/retroarch_system`, gałąź `main`, `bios/Sinclair/ZX Spectrum/`). SHA-1 i MD5 obu plików zgadzają
  się z Sinclair Wiki. To zewnętrzne lustro, a nie źródło uprawnione do udzielania licencji.
- W obu wersjach pod `$0700` jest `C9` (`RET`), co pasuje do wyłączania ROM-u po pobraniu opkodu.
- Prawa: Sinclair Research, 1983. Nie znaleziono jasnej zgody na redystrybucję. Zgoda Amstrada na ROM-y Spectrum
  **nie musi** obejmować Interface 1. Dlatego ROM dostarcza użytkownik (własny zrzut) do
  `roms/zxspectrum/if1-2.rom`. Katalog `roms/` jest w `.gitignore`; pliku nie dodajemy do repozytorium.
- **[D]** Domyślnie `if1-2.rom`, w razie braku `if1-1.rom`. Plik weryfikowany po SHA-1; inny plik 8 KiB jest przyjmowany
  z ostrzeżeniem w logu. Bez ROM-u interfejsu nie da się podłączyć (Fuse robi tak samo **[F]**).
- Różnic działania między v1 i v2 nie ustalono **[?]**.

Sprawdzenie własnego pliku:

```powershell
Get-FileHash roms\zxspectrum\if1-2.rom -Algorithm SHA1
```

## 2. Zachowanie sprzętu

### 2.1. Przełączanie ROM-u **[F]**

| Zdarzenie | Adres początku instrukcji | Moment |
|---|---|---|
| włączenie ROM-u IF1 | `$0008` lub `$1708` | **przed** pobraniem opkodu (opkod czytany już z IF1) |
| wyłączenie | `$0700` | **po** pobraniu opkodu (opkod czytany jeszcze z IF1) |

- Obraz 8 KiB jest widoczny w `$0000–$1FFF` i powtórzony w `$2000–$3FFF` (tak mapuje Fuse; zachowania sprzętu
  nie potwierdzono **[?]**).
- Reset: ROM IF1 wyłączony.
- Przyjęcie przerwania nie jest pobraniem instrukcji spod PC i nie może przełączać ROM-u **[D]**.

### 2.2. Porty

Fuse rozróżnia porty wyłącznie po **A3 i A4** (`port & 0x18`) **[F]**:

| A4 A3 | Port zwyczajowy | Funkcja |
|---|---|---|
| 00 | `$E7` | dane Microdrive |
| 01 | `$EF` | sterowanie / status |
| 10 | `$F7` | RS-232 i sieć ZX Net |
| 11 | — | nie IF1 (np. `$FE`, `$FD`, `$1F`, `$FB`) |

Wszystkie trzy porty mają A5=1, więc nie kolidują z Kempstonem (A5=0). **[D]** Gdy nietypowy adres trafia w oba,
wygrywa Kempston (zgodnie z obecną kolejnością w `ZxBus`).

Odczyt `$EF` (bazowo `$FF`) **[F]**:

| Bit | Sygnał | Wartość 0 oznacza |
|---|---|---|
| 0 | WR-PROT | kartridż chroniony przed zapisem |
| 1 | SYNC | wykryta synchronizacja |
| 2 | GAP | (zerowane razem z SYNC w modelu Fuse) |
| 3 | DTR | linia DTR nieaktywna |
| 4 | BUSY | linia sieci nieaktywna |

Bez podłączonego RS-232 i sieci DTR i BUSY są w Fuse zerowe, więc bezczynny odczyt to `$E7` (przed uwzględnieniem
napędu).

Zapis `$EF` **[F]**/**[W]**:

| Bit | Sygnał | Uwagi |
|---|---|---|
| 0 | COMMS DATA | dana rejestru wyboru napędu; wybiera też RS-232/sieć |
| 1 | COMMS CLK | przesunięcie na **zboczu opadającym** (1 → 0) |
| 2 | R/W | 1 = odczyt, 0 = zapis |
| 3 | ERASE | 0 = kasowanie |
| 4 | CTS | RS-232 |
| 5 | WAIT | synchronizacja sieci |

Model Fuse nie używa bitów R/W i ERASE: o kierunku decyduje to, czy program wykonuje `IN` czy `OUT` na `$E7` **[F]**.

### 2.3. Wybór napędu **[F]**

Łańcuch do 8 napędów to rejestr przesuwny. Na zboczu opadającym COMMS CLK:

```text
silnik[7..1] = silnik[6..0]
silnik[0]    = (COMMS DATA == 0)      // linia jest zanegowana względem rejestru [W]
```

ROM wybiera napęd n, przesuwając jeden aktywny bit na pozycję n. Działa tylko napęd z włączonym silnikiem.

### 2.4. Taśma i głowica (model Fuse) **[F]**

Taśma to pętla `n × 543` bajtów, `n` = 10…254. Model jest **sterowany dostępami procesora, nie czasem**.

Stan napędu: `headPos`, `transferred`, `maxBytes`, `gap=15`, `sync=15`, `lastByte`, tablica `preamble[512]`
(indeksy 0–253 nagłówki, 256–509 rekordy; wartość `0xFF` = blok sformatowany).
Numer wpisu: `headPos / 543 + (maxBytes == 15 ? 0 : 256)`.

**Wyrównanie** (po każdym dostępie do `$EF`, odczycie i zapisie), dla każdego napędu:
przesuwaj głowicę, aż `headPos % 543` to `0` albo `15`; `transferred = 0`;
`maxBytes = 15` dla `0` (nagłówek), `528` dla `15` (rekord: 15 + 512 + 1).

**Odczyt `$EF`**, napęd z silnikiem i kartridżem, blok sformatowany: przez 15 odczytów GAP i SYNC = 1; potem 16 odczytów
z GAP i SYNC = 0; liczniki wracają do 15. Blok niesformatowany: bity pozostają 1.
WR-PROT = 0 dla chronionego kartridża. Na końcu wyrównanie.

**Odczyt `$E7`**: jeśli `transferred < maxBytes`, to `lastByte = taśma[headPos]` i głowica o 1 dalej;
`transferred++`. Wynik to iloczyn logiczny `lastByte` wszystkich aktywnych napędów, zaczynając od `$FF`.

**Zapis `$E7`**: najpierw 12 bajtów preambuły, których **nie** zapisujemy w obrazie:
10 × `$00`, potem 2 × `$FF`. Liczy je `preamble[blok]`; po poprawnej dwunastce przy 13. bajcie blok staje się
sformatowany. Bajty o numerach 12 … `maxBytes+11` trafiają na taśmę i przesuwają głowicę. `transferred++`.

**Kartridże**: wczytany obraz — wszystkie bloki sformatowane. Nowy — wypełniony `$FF`, bloki niesformatowane,
bez ochrony zapisu (trzeba wykonać `FORMAT`).

**Reset**: silniki wyłączone, `headPos = 0`, `gap = sync = 15`, `transferred = 0`.

Uproszczenia, które przejmujemy świadomie: brak prawdziwego czasu (sprzęt: pętla ok. 8–10 s **[W]**), brak błędów
nośnika i rozciągania taśmy, brak konfliktu przy kilku silnikach poza iloczynem logicznym.

### 2.5. Format `.mdr`

- `n` sektorów po 543 B, `10 ≤ n ≤ 254`, plus opcjonalny bajt: różny od 0 = ochrona zapisu **[F]**/**[W]**.
  Poprawna długość: `długość % 543 ∈ {0, 1}`, od 5430 do 137 923 B. Pełny kartridż: 137 923 B.
- Sektor **[F]**/**[W]**: `HDFLAG(1) HDNUMB(1) —(2) HDNAME(10) HDCHK(1)` = 15 B, potem
  `RECFLG(1) RECNUM(1) RECLEN(2, LE) RECNAM(10) DESCHK(1)` = 15 B, `DATA(512)`, `DCHK(1)`.
- Emulacja przenosi bajty bez interpretacji; sumy i katalog liczy ROM. Parser sprawdza tylko długość **[D]**.
- Źródła różnią się w znaczeniu bitu 2 `RECFLG` i w numeracji sektorów. Nie wpływa to na emulację.

### 2.6. Zgodność modeli

| Model | Interface 1 | Źródło |
|---|---|---|
| 16K, 48K, Spectrum+ | tak | **[F]** `machines_periph.c`; `CAT`/`LOAD` sprawdzone testem z ROM-em v2 |
| 128K | tak | **[F]** |
| +2 (szary) | tak **[?]** | nie sprawdzono, którego zestawu peryferii Fuse używa dla +2 |
| +3 | nie | **[F]** zestaw +3 nie zawiera IF1 |

**[D]** Obsługiwane: 16K, 48K, Spectrum+ i 128K. +2 po potwierdzeniu w źródłach. Na TC2048, TS2068 i Pentagonie IF1 nie jest oferowany (niesprawdzony).

## 3. Projekt w WpfApp4

### 3.1. Elementy

```text
CpuZ80 / Z80Core ──(IZ80OpcodeFetchObserver)──► ZxInterface1 ──► ZxMemory (nakładka ROM)
ZxBus (porty A3/A4) ───────────────────────────► ZxInterface1 ──► ZxMicrodrive[0..7] ──► ZxMdrCartridge
```

| Element | Plik | Odpowiedzialność |
|---|---|---|
| `IZ80OpcodeFetchObserver` | `WpfApp4.Emu.Cpu.Z80` | `BeforeOpcodeFetch(pc)`, `AfterOpcodeFetch(pc)` |
| `ZxInterface1` | `WpfApp4.Emu.Machines.ZxSpectrum` | ROM, stronicowanie, porty, rejestr wyboru |
| `ZxMicrodrive` | j.w. | model z 2.4 dla jednego napędu |
| `ZxMdrCartridge` | j.w. | obraz `.mdr`: długość, ochrona zapisu, flaga zmian |

### 3.2. Haczyk w procesorze

Magistrala nie odróżnia pobrania instrukcji od zwykłego odczytu, a sprawdzanie PC w otoczce `Step()` zawiodłoby przy
przyjęciu przerwania. Haczyk (`CpuZ80.OpcodeFetchObserver`, **zaimplementowany**) siedzi w `Z80Core` w **dwóch**
miejscach, bo rdzeń ma dwie ścieżki pobrania pierwszego opkodu, obie **po** obsłudze przerwań:

- szybka ścieżka w `StepInstruction` (normalna praca),
- ścieżka T-stanów w `TickOpcodeFetch` (`TrackPins`, reset, dokończenie przerwanej instrukcji).

Drugi bajt po prefiksach (`CB`, `ED`, `DD`, `FD`), HALT i przyjęcie przerwania nie wywołują haczyka (Fuse też sprawdza
tylko początek instrukcji). Testy: `Z80OpcodeFetchObserverTests` (obie ścieżki).

Pomiar (Release, pętla z odczytami, zapisami, `CB`, `CALL`; 6 naprzemiennych przebiegów, bez obserwatora):
średnio 258,2 MHz przed i 258,1 MHz po — brak mierzalnej różnicy.

### 3.3. Pamięć

`ZxMemory.SetShadowRom(byte[]? rom16K)` (8 KiB powielone do 16 KiB). Nakładka jest nakładana na końcu przeliczania
stron, żeby przetrwała zapisy do `$7FFD`. Stronę 0 w tym czasie tylko czytamy. Odłączony interfejs nie zostawia
śladu na ścieżce odczytu pamięci.

### 3.4. Najpierw porządek w kontraktach urządzeń **[D]**

Są już dwa niemal identyczne kontrakty (`IEmulatorJoystickInterface`, `IEmulatorSoundInterface`). Zamiast trzeciego:

```csharp
public sealed record EmulatorExpansion(string Id, string Name, bool IsAvailable, bool IsAttached, string? UnavailableReason);

public interface IEmulatorExpansionController
{
    IReadOnlyList<EmulatorExpansion> Expansions { get; }
    bool SetExpansionAttached(string id, bool attached);   // resetuje maszynę
}
```

**Zaimplementowane w etapie 0** dla `kempston` i `melodik`; `interface1` dojdzie w etapie 1.
Blokada joysticka bez interfejsu: `IEmulatorJoystickController.JoystickUnavailableReason`.
Identyfikatory: `kempston`, `melodik`, `interface1`. MCP: `set_expansion` (`expansionId`, `attached`) oraz lista
`expansions` w odpowiedzi. Akcje `set_joystick_interface` i `set_sound_interface` zostają usunięte (nie były
wydane). Powód niedostępności: model bez obsługi albo brak ROM-u.

### 3.5. UI i MCP

- Karta „Interface 1 + Microdrive”: podłączenie, a dla każdego napędu: włóż, wysuń, nowy, zapisz, ochrona zapisu,
  nazwa pliku, lampka silnika. W etapie 1 jeden napęd.
- Napisy w `Strings.resx` i `Strings.pl.resx`.
- `emulator_media`: `microdrive_insert`, `microdrive_eject`, `microdrive_new`, `microdrive_save`,
  `microdrive_protect`; `driveIndex` 0–7 (napęd BASIC-a = indeks + 1).
- Odpowiedź: dla każdego napędu plik, liczba sektorów, silnik, ochrona zapisu, niezapisane zmiany.

### 3.6. Ochrona danych użytkownika **[D]**

- Zapisy emulatora zostają w pamięci. Na dysk trafiają przez `microdrive_save` albo przy wysunięciu, odłączeniu
  interfejsu, wyłączeniu maszyny i zamknięciu aplikacji.
- Zapis atomowy: plik tymczasowy, potem zamiana. Błąd zapisu zostawia kartridż włożony i jest pokazany użytkownikowi.
- Reset i zmiana modelu nie wyjmują ani nie gubią kartridży.

### 3.7. Zapis stanu

Natywny `.zxstate` zawiera stan podłączonego IF1, mapowanie ROM-u, silniki, pozycje głowic, liczniki, preambuły i kopie
kartridży. Wczytanie wymaga ROM-u IF1 na obsługiwanym modelu. Po zmianie pliku kartridża na hoście zapis przywróconej
kopii trafia do pliku `.conflict-*`. Starsze formaty `.sna` i `.z80` nie przechowują stanu IF1.

## 4. Testy

**Stan po etapie 1.** `ZxInterface1Tests` z prawdziwym ROM-em: 48K z ROM-em v1 i v2 — `CAT 1`, `LOAD *"m";1;"hello"`,
`LIST`; 128K z v2 — `cat 1` w 128 BASIC. Kartridż testowy buduje sam test (180 sektorów, suma kontrolna = suma modulo 255,
rekord pliku z `RECFLG = $06` i 9-bajtowym nagłówkiem); ROM go przyjmuje.

Testy `ZxTrDosMediaTests` i `Microdrive_NativeStateRestoresCartridgeWithoutOverwritingNewerFile` obejmują stan głowicy,
mapowanie ROM-u i ochronę nowszego pliku przy odtwarzaniu.

**Stan po etapie 2.** `ZxMicrodriveWriteTests` na 128K z ROM-em v1 i v2: `FORMAT` nowego kartridża, `CAT`, `SAVE`,
`LOAD` na drugiej maszynie z obrazu `.mdr`, `LIST`, `ERASE`; `SAVE` na chroniony kartridż daje
`Drive 'write' protected` i nie zmienia obrazu. `SAVE` w trybie 48K nie ma osobnego testu z ROM-em.

Rozstrzygnięcia przy implementacji **[D]**:
- Stan preambuł należy do kartridża, nie do napędu (u nas wysunięcie i ponowne włożenie nic nie zmienia).
- Na chronionym kartridżu głowica się porusza, ale nic nie jest nagrywane (Fuse w `port_mdr_out` tego nie sprawdza).
- Nowy kartridż ma 180 sektorów i od razu powstaje jako plik; istniejący plik nigdy nie jest nadpisywany.
- Plik tylko do odczytu działa jak kartridż chroniony i nie da się zdjąć tej ochrony.
- Zapis do pliku: przy `microdrive_save`, wysunięciu, włożeniu innego kartridża, odłączeniu interfejsu, zmianie na model
  bez IF1, wyłączeniu maszyny i zamknięciu aplikacji. Zapis jest atomowy (plik tymczasowy i zamiana). Nieudany zapis
  zostawia kartridż w napędzie i stary plik bez zmian. Gdy nie uda się przy zamykaniu aplikacji, kopia trafia do
  `%LOCALAPPDATA%\WpfApp4\recovery`.
- Między tymi zdarzeniami zmiany są tylko w pamięci: awaria lub zabicie procesu je traci.
- Zmiany w pliku zrobione przez inny program, gdy kartridż jest w napędzie, zostaną nadpisane przy zapisie.

Bez oryginalnego ROM-u (zawsze uruchamiane, syntetyczny ROM i programy Z80):

1. Haczyk: włączenie przed pobraniem pod `$0008`/`$1708`, wyłączenie po pobraniu pod `$0700`.
2. Przyjęcie przerwania przy PC=`$0008` nie włącza ROM-u.
3. Nakładka przetrwa `OUT $7FFD` na 128K; bez interfejsu pamięć i porty zachowują się jak dziś.
4. Porty: dekodowanie A3/A4; `$FE`, `$FD`, `$1F` nie trafiają w IF1.
5. Wybór napędu: zbocze opadające, przesunięcie przez 8 pozycji.
6. Sekwencja GAP/SYNC (15 + 16 odczytów), blok niesformatowany, WR-PROT.
7. Odczyt nagłówka i rekordu; zapis z preambułą i bez poprawnej preambuły; zawinięcie taśmy.
8. `.mdr`: długości graniczne (5430, 5431, 137 923) i błędne.
9. Zapis atomowy i brak utraty danych przy błędzie.

Z oryginalnym ROM-em (pomijane z komunikatem, gdy brak pliku):
`CAT 1` na gotowym obrazie; `FORMAT`, `SAVE`, `CAT`, `LOAD`; trwałość po wysunięciu i ponownym włożeniu.
Na żywo przez MCP: ten sam scenariusz. Polecenia BASIC-a 48K wymagają wpisywania słów kluczowych, więc trzeba
najpierw sprawdzić, czy `send_text` potrafi je wprowadzić (`CAT`, `FORMAT` i `"m";1;` używają trybu rozszerzonego).

## 5. Etapy

| Etap | Zakres | Gotowe, gdy |
|---|---|---|
| 0 ✅ | `IEmulatorExpansionController` dla Kempstona i Melodika; haczyk Z80 | testy zielone, wydajność bez mierzalnej zmiany |
| 1 ✅ | IF1: ROM i porty, 1 napęd, tylko odczyt | `CAT 1` i `LOAD *"m";1;` działają z prawdziwym ROM-em |
| 2 ✅ | zapis, `FORMAT`, nowy kartridż, trwałość | scenariusz z p. 4 przechodzi |
| 3 | 8 napędów w UI i MCP, +2 po weryfikacji | kopiowanie między napędami |

Poza zakresem: RS-232. ZX Net opisuje [zx-net.md](zx-net.md): bez kabla odczyt `$F7` pokazuje linię w spoczynku (`$FE`). Wcześniejsze założenie **[D]**: odczyt `$F7` zwraca `$FF`, zapis jest ignorowany; zachowania portu
bez urządzeń nie potwierdzono **[?]**.

## 6. Otwarte pytania

1. +2: potwierdzić zestaw peryferii w plikach maszyn Fuse.
2. Różnice w działaniu v1/v2 ROM-u.
3. Powielenie ROM-u w `$2000–$3FFF` na prawdziwym sprzęcie.

## 7. Źródła

- [Fuse 1.6.0 `if1.c`](https://sources.debian.org/data/main/f/fuse-emulator/1.6.0%2Bdfsg1-2/peripherals/if1.c)
- [Fuse 1.6.0 `z80_ops.c`](https://sources.debian.org/data/main/f/fuse-emulator/1.6.0%2Bdfsg1-2/z80/z80_ops.c)
- [Fuse 1.6.0 `machines_periph.c`](https://sources.debian.org/data/main/f/fuse-emulator/1.6.0%2Bdfsg1-2/machines/machines_periph.c)
- [libspectrum `microdrive.c`](https://sources.debian.org/src/libspectrum/1.4.4-1/microdrive.c/)
- [Sinclair Wiki: ZX Interface 1](https://sinclair.wiki.zxnet.co.uk/wiki/ZX_Interface_1)
- [Sinclair Wiki: ROM images](https://sinclair.wiki.zxnet.co.uk/wiki/ROM_images)
- [World of Spectrum: formaty plików](https://worldofspectrum.org/faq/reference/formats.htm)

Stałe `HEAD_LEN = 15`, `DATA_LEN = 512`, `BLOCK_LEN = 543` wyprowadzono z układu sektora w `microdrive.c`
i z formatu `.mdr`; samego pliku nagłówkowego libspectrum nie czytano.
