# viddemo - dema kart graficznych CGA, MDA, Hercules, EGA i VGA

`VIDDEMO.EXE` (C, Open Watcom, DOS 8086) pokazuje ekrany kart graficznych. Każdy ekran trwa ok. 2 s (`/T` to zmienia). Dowolny klawisz przechodzi dalej,
Esc kończy. Na końcu wypisuje wersję, wyniki samotestów (`[ OK ]`/`[FAIL]`), linie `ID OK` / `ID FAIL` po sekcjach i `KARTA OK` / `KARTA FAIL` po całej karcie.

## Uruchamianie

```
VIDDEMO                       wszystkie wykryte karty (EGA, VGA, potem CGA, MDA lub Hercules)
VIDDEMO CGA                   wszystkie sekcje karty (tak samo MDA, Hercules, EGA, VGA)
VIDDEMO EGA.G350              jedna sekcja
VIDDEMO EGA.G350 CGA.G640 EGA.TEXT    sekwencja: argumenty wykonują się po kolei
VIDDEMO EGA CGA.TEXT          mieszanie kart i sekcji jest dozwolone
VIDDEMO LIST                  lista sekcji z opisem; kończy od razu, bez zmiany trybu wideo
VIDDEMO VER                   wersja (albo /V, -V)
```

Identyfikator sekcji to `KARTA.EKRAN`, wielkość liter bez znaczenia:

| Sekcja | Zawartość |
|---|---|
| `CGA.TEXT` | tekst 80×25 i 40×25: tabela atrybutów, miganie albo jasne tło (3D8h bit 5), przewijanie sprzętowe (R12/R13), wygaszenie (3D8h bit 3); samotesty CRTC i 3DAh |
| `CGA.G320` | grafika 320×200: cztery pasy, palety 1 i 0 + intensywność + tło, tryb 5 |
| `CGA.G640` | grafika 640×200: siatka, szachownica, kolor pierwszego planu (3D9h) |
| `MDA.TEXT` | tekst 80×25: normalny, jasny, podkreślony, odwrócony, migający, ukryty; miganie albo jasne tło (3B8h bit 5); przewijanie; wygaszenie |
| `HERCULES.TEXT` | tekst 80×25 na Herculesie; atrybuty, podkreślenie, miganie i przewijanie |
| `HERCULES.G348` | grafika 720×348 1 bpp: ramka, wzór i cztery banki pamięci VRAM |
| `EGA.TEXT` | tekst 80×25: tabela atrybutów, miganie przez BIOS (AX=1003h), przemapowanie palety na 64 kolory (AX=1000h) |
| `EGA.G320` | grafika 320×200, 16 kolorów (tryb 0Dh) |
| `EGA.G640` | grafika 640×200, 16 kolorów (tryb 0Eh) |
| `EGA.G350` | grafika 640×350, 16 kolorów (tryb 10h): set/reset, XOR, tryb zapisu 2, maska bitów, tryby odczytu 0 i 1, paleta; ekran z przemapowaniem palety |
| `VGA.TEXT` | tekst 80×25 (znaki 9×16): tabela atrybutów, miganie przez BIOS, DAC: zapis i odczyt wpisu 6-bitowego, kolory tekstu przemapowane w DAC na rampę |
| `VGA.G12` | grafika 640×480, 16 kolorów (tryb 12h): set/reset, odczyt, ostatnia linia 480, paleta DAC przemapowana na rampę |
| `VGA.G13` | grafika 320×200, 256 kolorów (tryb 13h): 16×16 pól z palety BIOS, potem gradient zapisany w DAC (3C8h/3C9h) i odczytany (3C7h) |
| `VGA.MODEX` | Mode X 320×240 (chain-4 wyłączony, nowy CRTC): zapis przez maskę płaszczyzn 3C4h/02h, odczyt przez 3CEh/04h, ramka 320×240 |

Nazwa samej karty (`CGA`, `MDA`, `HERCULES`, `EGA`, `VGA`) rozwija się do wszystkich jej sekcji, w kolejności z tabeli; wtedy na końcu pojawia się `KARTA OK`/`KARTA FAIL`.

### Opcje (w dowolnym miejscu listy)

- `/T=sekundy` - czas jednego ekranu, 1..60 s (wartości spoza zakresu są przycinane), domyślnie 2. Dotyczy pauz między ekranami; kroki przewijania sprzętowego i wygaszenie zostają czasowe.
- `/K` - każdy ekran (i każdy etap z pauzą) czeka na klawisz, do oglądania na spokojnie. Esc nadal przerywa.

### Błędy i kody wyjścia

- Wszystkie argumenty są sprawdzane przed zmianą trybu wideo. Nieznany argument albo zła wartość `/T=` -> komunikat i uzycie, kod **2**.
- Sekcja (albo karta) której karta nie została wykryta, np. `EGA.G350` na maszynie tylko z CGA -> komunikat, kod **1**, nic nie zostaje uruchomione.
- Kod **0**, gdy wszystkie samotesty przeszły; kod **1**, gdy którykolwiek nie przeszedł.

## Co pokazuje każdy ekran

Tryby ustawia BIOS (INT 10h), więc EGA wymaga option ROM-u karty. Demo MDA na komputerze z kartą kolorową przełącza na czas pokazu
bity wyposażenia BIOS (0040:0010) i przywraca je przy wyjściu. Ekrany graficzne mają ramkę 1 px wzdłuż całego rastra (x = 0 i W-1, y = 0 i H-1).

`VIDDEMO VER` (albo `/V`) wypisuje wersję i datę kompilacji; ta sama linia (`VIDDEMO 1.4 (build ...)`) poprzedza wyniki na końcu każdego uruchomienia, więc od razu widać, czy na obrazie jest aktualny plik. Wersję (`VIDDEMO_VERSION` w `viddemo.c`) podbijaj przy każdej zmianie; `VidDemoTests` porównuje ją z obrazem.

## Budowanie i wgrywanie

```bash
wsl -d Ubuntu-26.04 -- bash -lc "cd /mnt/c/Users/przem/source/wpf-app && bash tools/viddemo/build.sh"   # -> VIDDEMO.EXE
python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img DEMOS/VIDEO/VIDDEMO.EXE=tools/viddemo/VIDDEMO.EXE
python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img VIDDEMO.EXE=tools/viddemo/VIDDEMO.EXE
dotnet test test/Emulation/WpfApp.Emu.Tests -c Release --filter VidDemoTests
```

## Uwagi o kartach VGA i EGA

- Karta VGA jest wykrywana przez INT 10h AX=1A00h (kod kombinacji wyświetlacza 7 albo 8); `VIDDEMO` bez argumentów uruchamia na niej sekcje EGA i VGA.
- EGA i VGA w trybie kolorowym nie odpowiadają pod portami monochromatycznymi 3B4h/3B5h/3BAh. `VIDDEMO` rozpoznaje Hercules po zmianie bitu 7 statusu 3BAh. MDA nie ma grafiki, a sekcja `HERCULES.G348` nie uruchomi się na MDA.
- Napisy graficzne przez BIOS (`gtext`) powinny mieścić się w jednym wierszu: dłuższy tekst zawija się i przewija ekran, co psuje samotesty odczytu.
