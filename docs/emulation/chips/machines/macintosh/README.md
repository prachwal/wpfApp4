# Układy Macintosh Classic

## Cel i zakres

Indeks peryferiów i układów Macintosha, w tym nowych elementów IWM, napędu Sony i wskaźnika. To katalog komponentów, nie deklaracja uruchamialności systemu.

## Stan

🟠 Działający pionowy zakres: System 4.1 uruchomiono na Mac Plus. System 6/7 i profile 128K/512K nie są potwierdzone. Szczegóły: [dokument Macintosha](../../../macintosh-classic.md).

## Układy i podzespoły

| Komponent | Kod | Stan |
|---|---|---|
| VIA 6522 | [wspólna implementacja](../../shared/via-6522/README.md) | 🟠 wspólny model; protokół maszyny osobno |
| SCC 8530 | [Scc8530.cs](../../../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Scc8530.cs) | 🟠 wspólny model zintegrowany z magistralą, bez części trybów i sygnałów |
| IWM / napęd Sony | [MacIwm.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacIwm.cs), [MacSonyDrive.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacSonyDrive.cs) | 🟠 obrazy `.dsk`, `.img` i `.dc42`; testy silnika i akceptacja ROM-u |
| RTC | [MacRtc.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacRtc.cs) | 🟠 model peryferyjny; zakres testów sprawdź w checkliście |
| Mysz | [MacPointerServo.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacPointerServo.cs) | 🟠 serwo wskaźnika; integracja wejścia jest po stronie modułu |

## Ograniczenia i dowody

Testy: [MacIwmTests](../../../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacIwmTests.cs), [MacSonyDriveTests](../../../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacSonyDriveTests.cs), [MacPointerServoTests](../../../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacPointerServoTests.cs), [MacintoshHardwareTests](../../../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacintoshHardwareTests.cs), [MacRomAcceptanceTests](../../../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacRomAcceptanceTests.cs). ROM jest lokalny i test akceptacyjny może być pominięty bez niego. Nie ma SCSI NCR 5380.

## Powiązane materiały

[Macintosh Classic](../../../macintosh-classic.md), [VIA 6522](../../shared/via-6522/README.md), [checklista](../../checklist.md).
