# cgademo - demo trybów graficznych CGA

`CGADEMO.COM` (592 B, asembler 8088, GNU as `.arch i8086`) pokazuje po kolei, po ok. 2 s każdy ekran: tryb 4 (320×200) z paletą 1,
tą samą klatkę z paletą 0 + intensywnością + niebieskim tłem, paletę 1 z intensywnością, tryb 5 (czarno-biały), tryb 6 (640×200: ramka, siatka,
przekątna i szachownica) i na końcu tekst `CGA OK`. Tryby ustawia BIOS (INT 10h), rysowanie idzie prosto do VRAM z przeplotem linii.

```bash
bash tools/cgademo/build.sh                     # w WSL -> CGADEMO.COM
python tools/make-freedos-hdd.py --floppy <FreeDOS 1.3 x86BOOT.img> --out images/ibm-pc-5150/freedos-hdd-10mb.img --add tools/cgademo/CGADEMO.COM
```

W aplikacji (IBM PC z dyskiem C:, najlepiej z filtrem „Standard”) wpisz `CGADEMO`. Bez GUI, z zapisem klatek jako PNG:

```powershell
$env:DOSDEMO_OUT = "$PWD\cga-frames"
dotnet test test/WpfApp.Emu.Tests -c Release --filter CgaDemoRun
```
