# Raporty weryfikacji profili PC

Katalog zawiera raporty regresji JSON z `tools/profile-verify`.
Nazwy plików odpowiadają identyfikatorom profili. ROM-y, dyskietki i programy
DOS pozostają poza tym katalogiem.

| Profil | Zakres | Pochodzenie |
|---|---|---|
| IBM PC/XT 5160 | L0 i L2 | Pomiar Release, fast, lokalny GLaBIOS 0.4.3-emu i dyskietka FreeDOS z Dhrystone oraz Landmark 2.00 |
| IBM PS/2 30 | L0 | Pomiar Release, fast, bez zasobów DOS; L2 pominięty |
| IBM PC/AT 5170 | L0 i L2 | Pomiar Release, fast, lokalny BIOS AT i EGA oraz dyskietka FreeDOS z Dhrystone i Landmark 2.00 |

Pomiary wykonano dla rewizji `dc97ce0b`. Raporty L2 zawierają skróty
wejść i odcisk konfiguracji. Nie są wynikami fizycznego sprzętu.
W PS/2 30 lokalny GLaBIOS zgłasza błąd klawiatury POST z aktywnym
planarnym interfejsem PS/2. Brakuje zweryfikowanego natywnego BIOS-u PS/2,
dlatego raport nie potwierdza rozruchu ani benchmarków L2.

Przed aktualizacją pomiarów sprawdź wersje zasobów i przejrzyj różnice.
Test Slow porównuje wynik L2 tylko tam, gdzie raport go zawiera.
Procedurę opisuje [zgodność](../../docs/emulation/compatibility.md).

Sposób wykonania pomiaru i konfigurację ścieżki opisuje
[weryfikacja profili](../../docs/emulation/profile-verification.md).
