# vgademo - demo karty VGA

`VGADEMO.COM` (349 B, asembler 8086, GNU as `.arch i8086`) pokazuje po kolei, po ok. 2 s każdy ekran: tryb 03h (tekst 80×25, znaki 9×16)
z 16 pasami tła i kolorowym napisem, tryb 12h (640×480×16, 16 poziomych pasów zapisanych przez tryb zapisu 2 rejestru grafiki), tryb 13h
(320×200×256: paleta ustawiona w DAC przez 3C8h/3C9h, na górze gradient, na dole 8 pionowych pasów) i na końcu tekst `VGA OK`.
Tryby ustawia BIOS (INT 10h). Mode X, split screen i pixel panning nie są w tym demie.

```bash
bash tools/vgademo/build.sh                     # w WSL -> VGADEMO.COM
python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img "DEMOS/VIDEO/VGADEMO.COM=tools/vgademo/VGADEMO.COM"
```

W aplikacji (preset `xt-vga`, obraz z FreeDOS-em na C:) wpisz `\DEMOS\VIDEO\VGADEMO`. Bez GUI, ze zrzutami do `%TEMP%\vga-demo`:

```powershell
$env:WPFAPP_SLOW_TESTS = "1"; $env:WPFAPP_TEST_ROMS = "<repo>\roms"; $env:WPFAPP_TEST_IMAGES = "<repo>\images"
dotnet test test/Emulation/WpfApp.Emu.Tests -c Release --filter "FullyQualifiedName~VideoDemoRunTests.Xt_Vga"
```

Zrzuty: `vga-12h.png` (640×480), `vga-13h.png` (320×200), `vga-03h-text.png` (720×400; tylko bloki tła komórek, bez glifów).
Każdy zrzut to ostatnia pełna klatka trybu (rysowanie 13h trwa kilka kroków emulacji).
