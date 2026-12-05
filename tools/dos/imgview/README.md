# IMGVIEW

Przeglądarka obrazów napisana w C. Obie wersje centrują obraz, zachowują jego proporcje i pokazują przezroczystość na czarnym tle.

## DOS od 8086

Zbuduj w WSL lub Linuksie z Open Watcom 2. Skrypt pobiera źródła libpng i zlib i sprawdza ich sumy SHA-256.

```bash
bash tools/imgview/build.sh
```

Skopiuj `tools/imgview/IMGVIEW.EXE` i plik PNG na dysk dostępny w DOS-ie, np. na dysk `D:` udostępniany z `media/dos/shared`. Uruchom z wiersza poleceń DOS-u.

```dos
IMGVIEW OBRAZ.PNG
IMGVIEW /LIST
IMGVIEW OBRAZ.PNG /M=0012
```

Program wykrywa kartę i wybiera tryb z największą głębią koloru, a w jej obrębie z największym rastrem. `+` lub `PgDn` przechodzi do kolejnego trybu, `-` lub `PgUp` do poprzedniego. `Esc` przywraca tryb sprzed uruchomienia. `/LIST` wypisuje wykryte tryby wraz z kodami szesnastkowymi dla `/M=`.

Program obsługuje wybrane tryby Hercules, CGA, EGA, MCGA i VGA oraz bankowane tryby VESA VBE 1.2 lub nowszego. VESA udostępnia 8 bpp na kartach zgodnych z VGA oraz bezpośredni kolor 15, 16, 24 i 32 bpp, zależnie od BIOS-u. PNG może mieć do 8192 × 8192 pikseli. Dekoder czyta wierszami, obsługuje paletę, kanał alfa i przeplot Adam7. Rozmiar rzeczywiście dostępny zależy od wolnej pamięci DOS-u.

## Windows 10/11

W wierszu poleceń **x64 Native Tools Command Prompt for Visual Studio** uruchom poniższe polecenie. Kompilacja wymaga MSVC i Windows SDK.

```cmd
tools\imgview\build-windows.cmd
tools\imgview\IMGVIEW-WIN.EXE "C:\Obrazy\obraz.png"
```

Możesz też uruchomić EXE i użyć **Plik → Otwórz** (`Ctrl+O`). Windows Imaging Component obsługuje m.in. PNG, JPEG, BMP, GIF i TIFF. Podgląd pokazuje pierwszą klatkę lub stronę.

**Tryb ekranu** pokazuje rozdzielczości, głębie koloru i częstotliwości zgłaszane przez sterownik monitora, na którym jest okno. Wybrany tryb obowiązuje tymczasowo. **Przywróć tryb pulpitu** lub zamknięcie programu (`Esc`) przywraca ustawienia sprzed pierwszej zmiany. Aby wybrać tryb drugiego monitora, przenieś na niego okno i ponownie otwórz menu.
