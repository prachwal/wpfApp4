# tools/pctest

Own DOS test programs for the 80386 core (`R386`, `PM386`, `FPU387`, `PAGING`, `V86`). Only the `.ASM` sources are in git; the `.EXE` files are not.

Syntax is MASM/Open Watcom `wasm` (`.386`, `.model small`, `segment ... use16`, `assume`). Build, e.g. with Open Watcom:

    wasm -zq -3 -ms -fo=r386.obj R386.ASM
    wcl -zq -bt=dos -3 -ms -os -s -fe=R386.EXE r386.obj

(`-2` instead of `-3` for `PM386`; see `build.sh` in the wpf-app repository, `tools/pctest/build.sh`, for the exact flags.) Put the resulting `.EXE` next to the sources.

Missing in WSL: Open Watcom (`wasm`, `wcl`; wpf-app expects it in `~/watcom`). WSL has only GNU `as`/`ld`/`objcopy`, which cannot assemble this source without a rewrite (MASM directives, DOS MZ output with relocations), so there is no GNU `build.sh`.

The acceptance tests in `WpfApp4.Emu.Cpu.I80386.Tests` skip with this message when an `.EXE` is absent.
