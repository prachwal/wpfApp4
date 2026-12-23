# POST i rozruch 386 — weryfikacja 7.7.4

## Stan

Plan, aktualizacja 2026-12-23. FreeDOS i wybrane usługi BIOS potwierdzone. MS-DOS 5/6 pozostaje niezweryfikowany.

## Próby

W Release dwa testy `Pc386RealBiosTests` przeszły bez pominięć. Sprawdzają POST bez nośnika oraz rozruch FreeDOS z dyskietki do promptu.

```powershell
$env:WPFAPP4_PC_AT_FLOPPY144 = (Resolve-Path images/boot-floppies/freedos-486-diag.img).Path
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/WpfApp4.Emu.Machines.Pc.Tests.csproj -c Release --no-restore -m:1 -nr:false --nologo -v minimal --filter 'FullyQualifiedName~Pc386RealBiosTests.BochsBios_ShouldRunPostOn80386AndReachTheBootMessage|FullyQualifiedName~Pc386RealBiosTests.FreeDos144Floppy_ShouldBootOn80386ToThePrompt'
```

Próba MCP bieżącego hosta Debug uruchomiła Bochs 3.0.devel BIOS, FreeDOS 2043 i FreeCOM 0.86 do `C:\\>`. HIMEMX 3.39 zgłosił się przy starcie. `MEM` wykazał 15 360 KiB Extended (XMS) i 16 384 KiB pamięci całkowitej. Program diagnostyczny potwierdził tryb wideo 03h przez INT 10h/0Fh, poprawną geometrię dysku przez INT 13h/08h oraz wykonanie odczytu stanu klawiatury INT 16h/02h.

```powershell
python -u scripts/check-pc-386-post-mcp.py --image images/generic-pc-386/generic-pc-386-hdd-60mb.img
```

Skrypt uruchamia własny host, wybiera `pc386-vga`, kopiuje lokalny obraz FAT12/16 i zmienia CONFIG.SYS/AUTOEXEC.BAT wyłącznie na kopii. Wymaga w obrazie `FREEDOS/BIN/MEM.EXE`, `HIMEMX.EXE` i `COMMAND.COM`. Weryfikuje zapisane wyniki po odmontowaniu kopii. Zamyka własną instancję i usuwa kopię. Wymaga lokalnych ROM-ów Bochs i VGA oraz wolnego portu MCP 51923.

SHA-256 użytych plików

- BIOS Bochs `D8848F08E6C832144D906D2C2175469A818A54062D42E8C7E60895B9E9AA930C`
- VGA `DFCD19E09D86784517D29AD5D97DBB92ADC918D40C1AB6BD7637827A1F6320D4`
- HDD `63517B235E2DA0DF7B79D0ED3B33BB40F0A80557EC8F7F1B37A945B235B9960A`
- Dyskietka `A65C4305C8EF7B8793E4D7BD4E91E51CE68F951CA8AB3F2BF363C476426E8992`

## Ograniczenia

Nie znaleziono lokalnego obrazu MS-DOS 5/6 o potwierdzonym pochodzeniu. Próba FreeDOS nie potwierdza zgodności z tymi wersjami. Późniejszą próbę lokalnego MS-DOS 6.22 oraz HIMEM/EMM386 i UMB/EMS opisuje [weryfikacja 7.10.2](2026-12-23-i386-memory-dos4gw-verification.md). Pliki ROM i obrazy pozostają lokalne.

## Powiązane materiały

- [Maszyny PC](../machines/pc.md)
- [Testy rzeczywistego BIOS-u](../../../tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/Pc386RealBiosTests.cs)
- [Próba MCP](../../../scripts/check-pc-386-post-mcp.py)
