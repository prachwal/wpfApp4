---
name: emulation-performance
description: Measure, implement, and verify performance improvements in WpfApp4 emulation hot paths, especially CPUs, buses, devices, and render loops.
---

# Emulation performance work

Use this skill when the user asks to optimize or investigate performance in emulation code. Follow the emulation requirements in `src/Emulation/AGENTS.md`; this skill gives the practical loop for finding and proving a useful optimization. Correct emulated hardware behavior takes priority over speed.

## 1. Find a measurable target

1. Read `docs/architecture.md` and the relevant emulation notes before changing a non-trivial path. Locate the CPU/device loop, its callers, the bus contract, and existing tests or benchmarks.
2. Name the operation that is slow and the workload that exercises it: for example, instruction fetch in V86 paging, a 32-bit RAM operand loop, a peripheral tick, or frame rendering. Do not optimize a neighboring method based only on appearance.
3. Check for an existing `perf-reviewed` marker. Reuse its benchmark and skip unchanged code with a fresh marker. If the code changed after the marker, remeasure it.
4. Measure the unmodified code in `Release` with the same machine/profile, memory layout, instruction/data sequence, cycle count, and build settings that will be used after the change. Warm up consistently and use the benchmark's repeated-run method (the CPU performance tests use best of five). Record elapsed time, throughput, real-time percentage where applicable, and allocated bytes.
5. If no benchmark exercises the suspected hot path, add the smallest deterministic benchmark that does. Keep benchmark setup and work identical between before and after runs; do not use wall-clock boot time or an unrelated workload as a substitute.

For Windows .NET profiling, `dotnet-trace list-profiles` shows `cpu-sampling` as Linux-only. When using `dotnet-sampled-thread-time`, attach to the workload process (`testhost.exe` for a test), not the `dotnet test`/MSBuild parent. `report topN` aggregates all process threads and can be dominated by test-runner waits; convert the trace to Speedscope and inspect the thread whose call stack contains the measured test/workload. Report method time relative to that thread's `CPU_TIME`, not the all-thread total, and include the exact collect/convert commands. Keep the `.nettrace` available until the report values are checked; remove temporary trace and Speedscope files afterward unless they are a requested deliverable. Reject a trace that ends with a broken/incomplete event stream.

Before editing, write down the hypothesis in one sentence: “This workload spends time in ___ because ___; the proposed change removes ___ from the common case while preserving ___.” If measurements do not support the hypothesis, stop or choose a better target.

## 2. Make one small change at a time

- Change only the measured hot path and the minimum contract/tests needed to support it. Avoid broad refactors bundled with a performance change; they make results and regressions hard to attribute.
- Prefer removing demonstrated repeated work from the common case: redundant translation, bounds/state checks, virtual calls, decoding, or recomputation. Use tables, compact state, and direct access only when measurement shows they help.
- For a fast path, make its guard explicit and cheap, and retain a correct fallback for every case outside that guard. The fallback is part of the implementation, not an exceptional afterthought.
- Preserve memory mapping, device side effects, synchronization hooks, exceptions, privilege checks, interrupts, and cycle accounting. For x86 memory access, explicitly consider VGA/ROM boundaries, A20 wrapping, paging permissions and dirty bits, segment limits, alignment faults, and cross-page accesses where relevant.
- An optional feature that is off by default must have no measurable cost while disabled. Measure the disabled case as well as the enabled case.
- Do not add abstractions for a single call site, speculative caches, or configurable tuning knobs unless the measured design requires them.

Typical examples from this codebase:

- Direct dense-RAM access is safe only when the physical address is in ordinary RAM; VGA, BIOS, A20-wrap, sparse/extended memory, and non-supporting buses must retain the bus path.
- A paging cache hit may skip a page walk only when generation, page, privilege, permissions, and write-protect state match. A write hit must not precede the writable/dirty checks.
- An idle FPU fast path may skip FPU work only while the coprocessor is known idle; busy cycles and pending errors still need the original handling.
- A decoder cache may handle a deliberately supported subset and send all other encodings or boundary cases through the existing decoder.

## 3. Prove correctness before accepting speed

1. Add or update focused tests for the changed behavior and its fallback boundaries. Include the architectural quirk in a test when a hardware behavior is non-obvious.
2. Run the relevant test projects in `Release`, then the associated machine or module tests. For changes touching a PC machine, follow the docs-sync requirements in `src/Emulation/AGENTS.md` and run the applicable checklist validation.
3. Re-run the exact baseline benchmark after the change, with the same settings. Compare throughput as well as elapsed time; lower milliseconds are better, while higher cycles/second and real-time percentage are better. Compare allocation counts too.
4. If the result is within measurement noise, repeat the same benchmark. If a target workload regresses or the disabled-feature case gains overhead, revert that optimization before trying another. Do not keep a change merely because another workload improved.
5. For a sequence of optimizations, keep each accepted stage independently measurable. Record each stage's before and after values so a later regression can be traced to the change that caused it.

Never relax correctness tests or alter benchmark work to make a result look faster. If a test fails, diagnose whether the change caused it; do not label it unrelated without checking the affected code path and reproducing the failure.

## 4. Record the result

For every changed hot method or class, add the project-required comment:

```csharp
// perf-reviewed YYYY-MM-DD: <change and measured before -> after values, including allocations>
```

Use actual numbers from the same benchmark. If one workload improved and another regressed, state both; the decision to keep or revert must follow the acceptance rule above. Keep the comment current when the implementation or measurement changes.

In the final report, state:

- the measured bottleneck and the change made;
- benchmark setup and before/after numbers, including allocations;
- the correctness tests and build result;
- any workload that regressed, measurement that was noisy, or runtime check that could not be completed.

Do not commit or push unless the user asks.
