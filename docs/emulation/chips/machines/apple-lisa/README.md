# Układy Apple Lisa

## Stan

🟠 MMU, VIA, SCC i monochromatyczny framebuffer mają implementację i testy ROM-free; maszyna nie uruchamia jeszcze systemu Lisa.

## Komponenty

- MMU: [LisaMmu.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaMmu.cs), karta [Lisa MMU](lisa-mmu/README.md).
- Wideo: [LisaVideo.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaVideo.cs), karta [framebuffera](lisa-video/README.md).
- VIA 6522 i SCC 8530: wspólne modele; [VIA](../../shared/via-6522/README.md), [SCC](../../shared/scc-8530/README.md).
- Brakujące elementy: COPS/klawiatura, działający FDC/nośniki, audio i boot systemu. [Dokument Apple Lisa](../../../apple-lisa.md).

## Powiązane materiały

[Checklista](../../checklist.md), [Apple Lisa](../../../apple-lisa.md).
