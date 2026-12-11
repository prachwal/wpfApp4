# Apple Macintosh Classic — stan emulacji

Maszyna `macintosh` składa istniejący rdzeń `Cpu68000`, pamięć RAM, resetowy overlay ROM i VIA 6522. Implementacja jest pionowym MVP sprzętu, nie emulatorem uruchamiającym System 6/7.

## Profile i ROM-y

| Profile | RAM | PRAM RTC | ROM wymagany lokalnie |
| --- | ---: | ---: | --- |
| `mac-128k` | 128 KiB | 20 B | `roms/macintosh/mac-128k.rom` (64 KiB) |
| `mac-512k` | 512 KiB | 20 B | `roms/macintosh/mac-512k.rom` (64 KiB) |
| `mac-plus` | 1 MiB w MVP | 256 B | `roms/macintosh/mac-plus.rom` (128 KiB) |

ROM-y nie są częścią repozytorium. Bez właściwego pliku emulator tworzy pusty ROM i pokazuje ten stan w panelu. Profile Mac Plus z większą pamięcią nie są obecnie udostępnione.

## Obecny pionowy zakres

- 24-bitowa magistrala 68000; przy resecie ROM jest widoczny pod `$000000–$00FFFF`, a jego alias `$400000–$4FFFFF` pozostaje widoczny także po wyłączeniu overlay.
- RAM dekodowany pod `$000000–$3FFFFF` po wyłączeniu overlay i mirrorowany modulo rozmiaru profilu.
- VIA 6522 pod `$EFE1FE–$EFFFFE`, odbicia co `$200`, even byte lane. Współdzielony VIA z `Devices.C64` taktowany jest przez dzielnik CPU `/10`. PA4 overlay wykorzystuje efektywny stan linii z ORA/DDRA i wejścia; samo zapisanie ORA nie zmienia linii, jeśli DDRA pozostawia PA4 jako wejście. Dzielnik rastrowy 370 × 352 taktów CPU przełącza PB6 podczas HBlank i CA1 przy wejściu w VBlank; IRQ VIA trafia do CPU na poziomie 1. Stan linii i faza rastra są zapisywane w migawce.
- Monochromatyczny framebuffer 512×342, MSB-first, czytany bezpośrednio z RAM: strona główna zaczyna się `RAM size - 0x5900`; druga `RAM size - 0xD900`, wybierana bitem 6 portu A.
- Provider audio wydobywa 370 próbek z wysokich bajtów słów RAM na klatkę. PA3 wybiera stronę (1 = główna `RAM size - 0x0300`, 0 = alternatywna `RAM size - 0x5F00`); PA6 analogicznie wybiera ekran (1 = główny `RAM size - 0x5900`, 0 = alternatywny `RAM size - 0xD900`), PA0–PA2 wybierają jeden z ośmiu poziomów, a PB7 w stanie wysokim wycisza. Pole głośności jest odwzorowane liniowo 0–7 jako HLE; źródło potwierdza osiem poziomów, ale nie ich analogową krzywą tłumienia. Strumień mono działa w WinMM z ustawieniami urządzenia, głośności i mute aplikacji; WAV jest 16-bit mono PCM, 22 254 Hz. Źródło Apple opisuje 370 słów na klatkę 60,15 Hz (~22,25 kHz), VIA volume PA0–PA2, wybór strony PA3 i enable PB7: [Apple Macintosh 128K/512K Technical Information, pp.9–11](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=9).
- RTC podłączony do PB0 (dane), PB1 (zegar), PB2 (enable, aktywne zero); komendy i dane przesuwane MSB-first. Sekundy są 32-bitowe od 1904-01-01. PRAM ma 20 B w 128K/512K oraz 256 B w Plus (rozszerzony protokół adresu). `$35` + `$55` odblokowuje zapis, `$35` + `$D5` blokuje. RTC tyka przy istniejącym impulsie jednosekundowym CA2. Przy 343-0042-B PRAM używa komendy rozszerzonej i dodatkowego bajtu adresu. [Opis układu 343-0040](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=29); [343-0042-B i extended address](https://github.com/mamedev/mame/blob/master/src/mame/apple/macrtc.cpp).
- Klawiatura HLE jest podłączona do VIA SR: CB1 ma okresy zboczy 330/400 µs, a dane idą przez CB2; szerokość impulsu i setup/hold danych nie są modelowane. Obsługiwane komendy to Inquiry `$10`, Instant `$14`, Model `$16` i Test `$36`; brak zdarzeń zwraca `$7B`, Test `$7D`. Model zwraca `$09` dla M0110 w profilach 128K/512K oraz `$0B` dla M0110A w profilu Plus; wartości identyfikatorów pochodzą ze źródła wtórnego. `send_text` kolejkowuje key-down/key-up dla podstawowego zestawu ASCII z klawiatury 128K; wielkie litery wysyłają Shift. Testy potwierdzają MSB-first na liniach, ale wspólny VIA przesuwa wejściowy SR w prawo, więc surowy odczyt SR ma kolejność bitów odwrotną do bajtu na przewodzie; interpretacja tego przez firmware nie jest potwierdzona. Źródła: [specyfikacja klawiatury Apple, §5.1–5.8](https://mirrors.apple2.org.za/www.bitsavers.org/pdf/apple/mac/prototypes/1983_Twiggy/Macintosh_Keyboard_Specification_Nov83.pdf#page=4), [Guide to Macintosh Family Hardware, rozdz. 7](https://vintageapple.org/inside_o/pdf/Guide_to_Macintosh_Family_Hardware_2nd_Edition_1990.pdf#page=321), [TMK: Apple M0110 Keyboard Protocol](https://github.com/tmk/tmk_keyboard/wiki/Apple-M0110-Keyboard-Protocol).
- Snapshot obejmuje CPU, RAM, VIA, SCC, RTC/PRAM, klawiaturę, kolejkę/fazę myszy, resztę dzielnika `/10`, framebuffer i bufor audio. RTC/PRAM zachowuje stan po resecie emulatora.
- SCC 8530 ma źródłowo potwierdzone mapowanie rejestrów w magistrali (`$9FFFF8` odczyt, `$BFFFF9` zapis), oba kanały,
  autowektor poziomu 2, reset i snapshot. Hostowy panel szeregowy udostępnia kanał A (modem) jako transport bajtowy;
  odbiór ma ograniczoną kolejkę z backpressure. Nie ma jeszcze taktowania baud/framing/parity ani akceptacji z ROM-em/Systemem.
  Źródło mapowania A=modem, B=drukarka i zegara SCC 3,672 MHz: [Apple Macintosh Technical Information, sekcja THE SCC, pp.12,15](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=13).
  Mysz HLE łączy SCC DCD_A/B
  z VIA PB4/PB5 i używa PB3 jako aktywnego nisko przycisku; ruch z hosta przechodzi przez `IHostMouseSink` i jest
  dawkowany jednym zboczem na 8 000 cykli CPU. Częstotliwość jest ogranicznikiem HLE, bo źródło opisuje fazę, ale nie
  wyznacza emulowanego tempa impulsów.
- Źródło myszy: [Apple Macintosh 128K/512K Technical Information, pp.17–19](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/macintosh/Mac%20Hardware%20Info%20-%20Mac%20128K.pdf#page=18) określa DCD_A/B→X1/Y1, PB4/PB5→X2/Y2, kierunek dla zbocza i stan PB3; [MAME `mac128.cpp`](https://github.com/mamedev/mame/blob/master/src/mame/apple/mac128.cpp) pokazuje liniową realizację przełączeń DCD i faz kwadratury.
- Zegar Maca generuje przerwanie VIA CA2 (`1 SEC CLKOUT`) raz na 7 833 600 cykli CPU, z uwzględnieniem wybranego zbocza PCR,
  maski IER i fazy w migawce. Model emituje krótki impuls na granicy sekundy; nie odtwarza polaryzacji ani czasu trwania sygnału RTC.
- Moduł WPF używa standardowego widoku rastrowego, scoped DI, runtime controller, wyboru profilu, save states i debuggera. Debugger obejmuje przestrzeń 24-bitową.

## Ograniczenia

- Nie potwierdzono działania HLE z ROM-em/Systemem: lokalnych ROM-ów brak. `send_text` przyjmuje wyłącznie obsługiwane ASCII; pozostałe znaki zwracają `false`. Testy sprawdzają linie CB1/CB2, surowy SR i kwadraturę myszy bez firmware.
- SCC kanał B nie jest podłączony do osobnego urządzenia hosta; kolejka bajtów kanału A jest czyszczona przy resecie, zmianie profilu, odtworzeniu stanu i odłączeniu. W profilach 128K/512K `$600000-$6FFFFF` jest lustrem RAM (potrzebnym testowi RAM w ROM). IWM ma tylko rejestry stanu, trybu i statusu (bez napędu, bez transferu danych); brak stacji dyskietek i SCSI NCR 5380, `.dsk`/`.img`, `emulator_media` i obrazów startowych.
- VIA pozostaje częściowa: kształt i polaryzacja elektryczna 1SEC nadal są uproszczone (M1); test register jest zapisywany jako no-op. Nie deklarujemy odbioru systemowego bez ROM-u.
- Host odtwarza ostatnie próbki na granicy klatki; nie emuluje dokładnej fazy 44,9 µs odczytu ani analogowej charakterystyki wzmacniacza. WAV nagrywa próbki odebrane z tego strumienia, więc wymaga odczytu audio przez hosta lub wywołanie sesji.
- Testy sprawdzają wektory resetu, alias ROM, overlay sterowany DDRA/ORA, RAM mirroring, byte lane VIA/SCC, RTC/PRAM serial (w tym extended Plus), sekundy, ochronę zapisu, reset i snapshot, render 1-bitowy, PA0–PA3/PB7 audio, PB6/HBlank, CA1/VBlank, SCC IPL2 oraz nagłówek WAV 22 254 Hz. ROM boot test nie jest dostępny bez lokalnego firmware; nie deklarujemy zgodności systemowej.

## Weryfikacja wydajności

`MacintoshPerformanceTests` mierzy 100 renderów po rozgrzewce w Release, best-of-5, i wymaga 0 B alokacji w gorącej pętli. Kod nie alokuje bufora pikseli podczas renderowania.

Zobacz [plan implementacji](plans/m68000/03-macintosh-classic.md) oraz [inwentarz maszyn](machines-roadmap.md).
