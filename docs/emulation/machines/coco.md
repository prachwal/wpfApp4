# TRS-80 Color Computer / Dragon 32 (`coco`)

## Zakres

Moduł `WpfApp4.Modules.CoCo` udostępnia profile `coco` i `dragon32`. Magistrala `CoCoBus` emuluje 6809, SAM, MC6847 i dwa PIA 6820. Profile różnią się mapą klawiatury, pamięcią i mapowaniem kontrolera dyskowego.

## Peryferia

- Kaseta `.cas` i PCM `.wav` jest odczytywana przez wejście PA0 pod `$FF20`; przekaźnik silnika jest sterowany przez CA2. CAS wykorzystuje przebieg FSK 1200/2400 Hz. Odtwarzanie, zatrzymanie i przewijanie są dostępne w panelu. Zapis kasety nie jest obsługiwany.
- Kontroler WD1793 jest opcjonalny. CoCo używa zatrzasku `$FF40` i rejestrów `$FF48–$FF4B`, Dragon 32 rejestrów `$FF40–$FF43` i zatrzasku `$FF48`. Wymagany jest lokalny ROM `disk11.rom` lub `disk.rom` dla CoCo albo `ddos10.rom` lub `dragon-dos.rom` dla Dragona, o rozmiarze 8192 bajtów. Obrazy `.dsk` i nieskompresowane `.vdk` obsługują zapis sektorów. Surowe DSK mają 35, 40 lub 80 ścieżek, 18 sektorów po 256 bajtów na stronę. Zmiany trafiają do pliku przy zapisie lub wysunięciu dysku. Zewnętrzna zmiana pliku powoduje zapis osobnej kopii konfliktowej.
- Dragon 32: dane drukarki na `$FF02`, impuls strobe na PA1 `$FF20`, ACK na CA1. Wyjście trafia do wspólnej obsługi drukarek. Wbudowany port CoCo jest szeregowy i programowo taktowany przez PA1 TX oraz PB0 RX. Stan częściowej ramki obu kierunków jest zapisywany. Portu ACIA Dragon 64 nie emuluje profil Dragon 32.

## Weryfikacja i ograniczenia

Testy magistrali i kasety znajdują się w `WpfApp4.Emu.Machines.CoCo.Tests`, a zapisu obrazów w `WpfApp4.Modules.CoCo.Tests`. MCP potwierdził transmisję w obu kierunkach CoCo i wydruk Dragon 32 z ROM-ami diagnostycznymi. Start obu systemów z ROM-ami DOS i obrazami dysków wymaga osobnego sprawdzenia. Nie obsługujemy zamiennego kartridża i kontrolera DOS jednocześnie.

MCP udostępnia nośniki przez `emulator_media`, rozszerzenie przez `set_expansion`, druk przez `printer_raw`/`printer_save`/`printer_clear`, a port szeregowy przez `serial_*`.

## Źródła sprzętowe

- [Color Computer Technical Reference Manual](https://www.bighole.nl/pub/mirror/homepage.ntlworld.com/kryten_droid/coco/coco_tm_s3.htm)
- [Dragon 32 detailed memory map](https://dragon32.info/info/memmap.html)
- [Dragon disk controller and ROM mapping](https://www.kernelcrash.com/blog/emulating-roms-and-floppy-disks-on-the-dragon-32/2021/09/26/)

## Powiązane materiały

- [Roadmapa](../machines-roadmap.md)
- [Checklista](../machine-capabilities-checklist.json)
