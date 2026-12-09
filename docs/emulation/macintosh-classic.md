# Apple Macintosh Classic — stan emulacji

Maszyna `macintosh` składa istniejący rdzeń `Cpu68000`, pamięć RAM, resetowy overlay ROM i VIA 6522. Implementacja jest pionowym MVP sprzętu, nie emulatorem uruchamiającym System 6/7.

## Profile i ROM-y

| Profile | RAM | ROM wymagany lokalnie |
| --- | ---: | --- |
| `mac-128k` | 128 KiB | `roms/macintosh/mac-128k.rom` (64 KiB) |
| `mac-512k` | 512 KiB | `roms/macintosh/mac-512k.rom` (64 KiB) |
| `mac-plus` | 1 MiB w MVP | `roms/macintosh/mac-plus.rom` (128 KiB) |

ROM-y nie są częścią repozytorium. Bez właściwego pliku emulator tworzy pusty ROM i pokazuje ten stan w panelu. Profile Mac Plus z większą pamięcią nie są obecnie udostępnione.

## Obecny pionowy zakres

- 24-bitowa magistrala 68000; przy resecie ROM jest widoczny pod `$000000–$00FFFF`, a jego alias `$400000–$4FFFFF` pozostaje widoczny także po wyłączeniu overlay.
- RAM dekodowany pod `$000000–$3FFFFF` po wyłączeniu overlay i mirrorowany modulo rozmiaru profilu.
- VIA 6522 pod `$EFE1FE–$EFFFFE`, odbicia co `$200`, even byte lane. Współdzielony VIA z `Devices.C64` taktowany jest przez dzielnik CPU `/10`. PA4 overlay wykorzystuje efektywny stan linii z ORA/DDRA i wejścia; samo zapisanie ORA nie zmienia linii, jeśli DDRA pozostawia PA4 jako wejście. Dzielnik rastrowy 370 × 352 taktów CPU przełącza PB6 podczas HBlank i CA1 przy wejściu w VBlank; IRQ VIA trafia do CPU na poziomie 1. Stan linii i faza rastra są zapisywane w migawce.
- Monochromatyczny framebuffer 512×342, MSB-first, czytany bezpośrednio z RAM: strona główna zaczyna się `RAM size - 0x5900`; druga `RAM size - 0xD900`, wybierana bitem 6 portu A.
- Provider próbek audio wydobywa 370 próbek z parzystych bajtów słów RAM na klatkę. PA3 wybiera stronę (`RAM size - 0x0300` albo `RAM size - 0x5F00`), PB7 wycisza. Próbki są dostępne przez `MacVideoAudio` (`MacintoshMachine.VideoAudio` implementujący `IAudioStreamAvailability` / `IAudioStreamSource`), lecz nie są jeszcze podłączone do `Machine.AudioStreamSource`, odtwarzacza modułu ani nagrywania WAV.
- Snapshot obejmuje CPU, RAM, VIA, resztę dzielnika `/10`, framebuffer i bufor audio.
- SCC 8530 ma źródłowo potwierdzone mapowanie rejestrów w magistrali (`$9FFFF8` odczyt, `$BFFFF9` zapis), oba kanały,
  autowektor poziomu 2, reset i snapshot. To tylko bazowy interfejs układu: port hosta, transport szeregowy i mysz nie są podłączone.
- Zegar Maca generuje przerwanie VIA CA2 (`1 SEC CLKOUT`) raz na 7 833 600 cykli CPU, z uwzględnieniem wybranego zbocza PCR,
  maski IER i fazy w migawce. Model emituje krótki impuls na granicy sekundy; nie odtwarza polaryzacji ani czasu trwania sygnału RTC.
- Moduł WPF używa standardowego widoku rastrowego, scoped DI, runtime controller, wyboru profilu, save states i debuggera. Debugger obejmuje przestrzeń 24-bitową.

## Ograniczenia

- Klawiatura i tekst wejściowy nie są zaimplementowane; `TypeText` zwraca `false`.
- Hostowy port szeregowy, ruch myszy, IWM/stacja dyskietek i SCSI NCR 5380 nie są podłączone. Brak obsługi `.dsk`/`.img`, `emulator_media` i obrazów startowych.
- VIA pozostaje częściowa: PRAM nie jest zaimplementowany. Nie deklarujemy odbioru systemowego bez ROM-u.
- Wyodrębnienie próbek RAM nie odtwarza jeszcze kompletnego zegara dźwięku / host playback. Brak host WAV.
- Testy sprawdzają wektory resetu, alias ROM, overlay sterowany DDRA/ORA, RAM mirroring, byte lane VIA/SCC, render 1-bitowy, PB7 mute, PB6/HBlank, CA1/VBlank, SCC IPL2 i snapshot. ROM boot test nie jest dostępny bez lokalnego firmware; nie deklarujemy zgodności systemowej.

## Weryfikacja wydajności

`MacintoshPerformanceTests` mierzy 100 renderów po rozgrzewce w Release, best-of-5, i wymaga 0 B alokacji w gorącej pętli. Kod nie alokuje bufora pikseli podczas renderowania.

Zobacz [plan implementacji](plans/m68000/03-macintosh-classic.md) oraz [inwentarz maszyn](machines-roadmap.md).
