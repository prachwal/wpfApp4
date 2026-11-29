# MC6809 vectors

These compressed MOO vectors are selected from [`neetandev/m6809`](https://github.com/neetandev/m6809/tree/master/v1), which generates its MC6809 single-instruction data with MAME as the oracle. The test data is licensed under MIT-0; the source generator is BSD-3-Clause. The source repository documents its format, skipped opcodes, and known register-transfer differences in its [README](https://github.com/neetandev/m6809#mc6809-single-instruction-test-vectors).

The selected files exercise arithmetic, indexed and other addressing modes, page 10h/11h instructions, stack operations, branches, and register transfers. Reserved indexed postbytes and mixed-width TFR/EXG cases are skipped because their behavior is not defined by the MC6809 Programming Manual.
