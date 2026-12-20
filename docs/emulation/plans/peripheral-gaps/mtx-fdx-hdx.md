# MTX — FDX i HDX

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

FDX i HDX wymagają Communications Board. SDX na 0x10–0x14 jest osobnym rozwiązaniem.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx.

Manual serwisowy MTX opisuje magistralę dyskową Communications Board dla FDX/HDX. `MtxBus` obecnie ma tylko SDX z `_fdc`, `_sdxRom` i `_sdxControl`; porty 0x10–14 należą do SDX.

- [ ] Zbadać sterowniki FDX/HDX w MEMU oraz schematy. Rejestry i protokół HDX wymagają potwierdzenia; nie przypisywać im portów SDX bez dowodu.
- [ ] Zaprojektować osobne mapowanie i lokalne ROM-y po potwierdzeniu. Rozstrzygnąć konflikty portów Communications Board i SDX.
- [ ] Rozruch CP/M z FDX, odczyt/zapis na HDX oraz restore podczas transferu.

## Odbiór

- [ ] Rozruch CP/M FDX i odczyt/zapis na HDX z legalnymi lokalnymi obrazami; odrębne testy portów.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

