# CRTC 6845 / 6545

## Cel i zakres

Wspólny kontroler CRT używany przez CPC, PET i adaptery CGA, MDA oraz Hercules w PC.

## Stan

🟠 Implementacja wspólna działa w kilku rodzinach maszyn; zgodność odmian 6845/6545 i trybów specjalnych wymaga dalszej walidacji.

## Implementacja i dowody

- Kod: [Crtc6545.cs](../../../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Crtc/Crtc6545.cs).
- Dema: [Crtc6545Demo.cs](../../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Crtc6545Demo.cs), [PetCrtc80Demo.cs](../../../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/PetCrtc80Demo.cs).
- Szczegóły wariantów sprzętowych i maszyn: [inwentarz](../../inventory.md).

## Ograniczenia

Model wspólny nie oznacza identycznych rejestrów i timingów wszystkich kompatybilnych układów. Karta PC i dekodowanie obrazu są osobnymi elementami.

## Wybrane źródło porównawcze

- [MAME `mc6845.cpp`](https://github.com/mamedev/mame/blob/master/src/devices/video/mc6845.cpp) — implementacja rodziny z odnotowanymi odmianami i ograniczeniami.

## Powiązane materiały

[Inwentarz](../../inventory.md), [checklista](../../checklist.md).
