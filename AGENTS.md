# WpfApp4 — Project Guidelines

## Core principles (Karpathy)
- **Think before coding**: state your assumptions up front, ask when unsure, present options with trade-offs instead of picking one silently, and say so when a simpler solution exists.
- **Simplicity first**: write only the code the current problem needs; no unsolicited features, no abstractions for a single use, no speculative configurability — if it fits in 50 lines instead of 200, rewrite it.
- **Surgical changes**: touch only what the task requires, keep the surrounding style, formatting and comments as they are; clean up only what your own change orphaned, and never delete existing dead code without being asked (mentioning it is fine).
- **Goal-driven execution**: turn vague requests into verifiable success criteria (e.g. "write a test that reproduces the bug, then make it pass") and loop — implement, run the tests, fix — until every criterion is met; report what was verified and what was not.

## How these instructions are organized (read first)
- This root file holds only the core rules that apply to every task. Detailed instructions live where they are attached on demand:
  - `AGENTS.md` in a subdirectory (`src/Emulation/`, `src/Modules/`) is injected automatically when you read or edit files there.
  - Skills in `.agents/skills/` load via the `skill` tool when a task matches: `wpfapp4-runtime-mcp`, `emulation-performance`, `add-wpf-view`, `wpfapp4-module-architecture`.
  - `docs/` holds the design documentation; read the file a rule points at when the task touches that area.
  - OpenCode wiring lives in `opencode.jsonc` (MCP servers, permissions, `instructions`) and `.opencode/agents/*.md` (subagents: `mechanic`, `coder`, `explorer`, `verifier`, `debugger`, `analyst`).
- When adding a new rule or procedure, put it in the deepest applicable location, not here. This file may name it in one line (trigger + path); it must not inline it.
- If this file and a deeper file conflict, the deeper (closer to the task) file wins.

## Primary Workflow: In-App MCP Runtime Control & Diagnostics
- **Always prefer the embedded in-app MCP server** (`wpfapp4-runtime`, configured in `opencode.jsonc` and `App:McpServer` in `src/WpfApp4/appsettings.json`, default `http://127.0.0.1:51923/mcp`, health at `GET /health`) as the primary interface for runtime verification, UI testing, window/keyboard automation, and log analysis whenever `WpfApp4` is running.
- Load the `wpfapp4-runtime-mcp` skill before using it: it carries the connection procedure, the tool catalog (`MCP-TOOLS.md`) and the scripting tips. The tool schemas carry the argument shapes.
- A new user-facing emulator feature must also be reachable and observable through these tools, backed by a contract in `EmulatorExtensionContracts.cs`.
- **MCP Tool Design Strategy**: keep `tools/list` compact (~8–10 grouped domain tools: `app`, `ui`, `machines`, `emu`, `emu_debug`, `emu_media`, `media`, `music`, `tools`) with 1-sentence descriptions and `action` enums. Put per-machine quirks, examples, and long field notes in `.agents/skills/wpfapp4-runtime-mcp/MCP-TOOLS.md`, never in tool schemas. Add new operations as actions under the matching domain tool rather than introducing single-purpose top-level tools.
- Fall back to direct file/shell inspection only when the desktop app is not running.

## Stack & Architecture
- **WPF `.NET 10`** (`net10.0-windows`), C# 14 (`Nullable`, `ImplicitUsings`, `AnalysisLevel=latest-recommended`).
- **Fluent Theme**: `ThemeMode="System"` in `App.xaml`, runtime switching via `IThemeService` (`System`, `Light`, `Dark`).
- **Hosting & DI**: `Microsoft.Extensions.Hosting` in `src/WpfApp4/App.xaml.cs`, options in `AppOptions` (`appsettings.json`), persisted settings via `IUserSettingsService`.
- **MVVM & Localization**: `CommunityToolkit.Mvvm`, ViewModel-first navigation (`INavigationService` + per-module `*Templates.xaml`), runtime i18n via `ILocalizationService` (`pl-PL` default, `en-US`) backed by `Resources/Strings*.resx`.
- **Modular Architecture**: Shared contracts in `WpfApp4.Abstractions`; per-page modules in `src/Modules/WpfApp4.Modules.*` dynamically loaded via `App:Modules` in `appsettings.json`.
- **Versioning & Tests**: Global MSBuild version overrides (`-p:AppVersion=X.Y.Z`) in `Directory.Build.props` (`IAppVersionProvider`); `xUnit` test assemblies aligned 1:1 in `tests/` (`WpfApp4.Tests`, `WpfApp4.Abstractions.Tests`) and `tests/Modules/` (`WpfApp4.Modules.*.Tests`).

## Architecture Map & Working Mode
- Documentation entry point and structure: `docs/README.md`; follow `docs/documentation-standard.md` when adding or changing docs. Validate links with `pwsh -NoProfile -File scripts/validate-docs.ps1`. Map of layers, projects and where to look: `docs/architecture.md` (read first on any non-trivial task; update it when a layer or mechanism changes). Dependencies go only downward: app → modules → `WpfApp4.Abstractions` → `src/Emulation` (no WPF there).
- x86 import is tracked by the `wpfapp4-import` MCP server (`import_next`, `import_task`, `import_check`, `import_verify`); never overwrite files that `import_drift` shows as different.
- Roles: the user sets concept and direction and decides; the assistant plans, delegates and verifies. Delegate implementation to a cheaper tier (`.opencode/agents/`: `mechanic` / `coder` subagents), then build, run tests and check in the running app via MCP before reporting. Report plainly, without jargon, and say what was verified and what was not. Do not commit or push unless asked.
- Persona/jargon (Mechanicus tone) only in chat when the user wants it, never in code, commits or docs.

## Engineering Rules
- **Central Package Management**: Versions only in `Directory.Packages.props`; never in `.csproj`.
- **Zero Code-Behind Logic**: Keep `.xaml.cs` to `InitializeComponent()` (and `DataContext` in `MainWindow`).
- **Modern MVVM**: Use C# `partial` properties with `[ObservableProperty]` and `[RelayCommand]` (no `MVVMTK0045`).
- **Logging**: Use `[LoggerMessage]` source-generated partial methods (no `CA1848`).
- **Fluent Theme**: Always use `{DynamicResource ...}` for theme brushes/styles.
- **Localization**: Put all user-facing UI strings in `Resources/Strings.resx` (`en-US`) and `Resources/Strings.pl.resx` (`pl-PL`); never hardcode UI text in XAML/ViewModels.
- **Testability & Build**: Keep services behind interfaces, add xUnit tests for new ViewModels/services, require `0` warnings and `0` errors. xUnit array assertions: repeating `Assert.Equal(new[] { … }, actual)` in one class fails the build as `CA1861` — use `Assert.Single`/`Assert.Collection`, or a `static readonly` array.
- **UI Changes Need a Screenshot**: A change to XAML, `DataContext` wiring or a computed visibility/`IsXxxVisible` property is verified in the running app (`ui_interact` to toggle, `window_control` `screenshot`, then look at the PNG) before it is reported as done. Compiled XAML and unit tests do not catch a panel that stays collapsed, a `Visibility` bound against the wrong `DataContext` (set `DataContext` and `Visibility` on one element and the `Visibility` binding resolves against the new `DataContext`), or a header that clips in a narrow column. Raise `PropertyChanged` for every computed property a view binds to — the base class, not each derived one.

## Token & Model Optimization
- Dedicated subagents live in `.opencode/agents/` and spawn by their id: `mechanic` (DeepSeek V4 Flash via Kilo — mechanical edits, renames, `.resx` translations, boilerplate; the cheapest tier available in the catalog), `coder` (GLM 5.3 Flash — standard features, ViewModels/XAML, unit tests, well-scoped fixes), `explorer` (GLM 5.3 Flash — read-only codebase exploration), `verifier` (GLM 5.3 Flash — runtime checks via the wpfapp4-runtime MCP, incl. screenshots), `debugger` (DeepSeek V4.1 Flash — DeepSeek only where it has an edge: ambiguous multi-module debugging, deep verification with throwaway harnesses; ~2x the flash tier per task), `analyst` (GLM 5.3 — read-only escalation tier: high-stakes review and hot-path perf design, one-shot on distilled context). All models are routed through the Kilo Gateway provider; permissions and MCP servers are in `opencode.jsonc`.
- **Simple tasks on cheapest tier**: Proste czynności (pobieranie danych/ROM-ów z sieci, proste wyszukiwania, mechaniczne edycje, szablony nowych plików, tłumaczenia `.resx`, aktualizacje dokumentacji/checklist) zawsze zlecaj najtańszemu modelowi (`mechanic`).
- Plan, then delegate implementation/test loops to a subagent (any task with `3+` edits or `2+` files), so edit iterations run in a clean, cheaper context.
- Escalation discipline: `analyst` costs nothing until spawned — treat it as on-demand escalation, not a pipeline stage. Routine audits, reviews and verifications run on the flash tier (`explorer` + `coder`/`mechanic` + `verifier`); escalate to `analyst` only for high-stakes or measured work, and only with distilled context on a platter (facts consolidated from explorers), never raw codebase access.
- Batch independent reads, searches and edits in parallel; never re-read unchanged files; read only needed line ranges of large files.
- Run one chained verification command after all edits with terse output (`--nologo -v minimal`).
- Search with PowerShell, scoped to the directory you need — `pwsh -NoProfile -Command "Get-ChildItem src/Modules -Recurse -Include *.cs,*.xaml,*.json | Select-String -Pattern 'Pattern' -List"` — or `git grep` for tracked files. Do not use WSL/`rg` for searching; WSL is only for a genuinely Linux-only toolchain (the m68k binutils under `src/Emulation` diagnostics). Run `dotnet build`/`dotnet test` in Git Bash when `dotnet` is on its `PATH`; if Git Bash cannot find `dotnet`, run the same targeted command from PowerShell. Pass `python -u` for background scripts. Avoid heredocs and `-c` strings whose body contains backslash escapes (e.g. `\n` inside Python string literals): they break through the bash+Python quoting layers — build such strings with `chr(10)` or write the file with a file tool instead. `tasklist` piped to `grep` hangs in Git Bash (the call runs to its timeout): list processes with `powershell -NoProfile -Command "Get-Process -Name testhost,WpfApp4"`, and wait for a background suite by polling until no `testhost` remains (a full `dotnet test WpfApp4.slnx` takes ~12 min; one module project alone ~11 min, so the build also needs the app closed — a running `WpfApp4.exe` locks the output directory it loaded from, including `bin/Debug` and `bin/Release`, and fails the copy step).
- Suggest `/compact` after finishing a major milestone or when context exceeds ~150k tokens.

## Configuration Self-Tuning
- **Every coding turn ends with a configuration self-tune.** Before the final report, judge from that turn's own evidence whether the agent configuration still fits, and change it in the same turn when the evidence is concrete: a rule this `AGENTS.md` was missing or got wrong, a tier in `.opencode/agents/*.md` (model, description, instructions) or a permission/MCP entry in `opencode.jsonc` that cost time or quality, a skill or MCP tool the turn needed but was not offered.
- Tune from evidence only: a repeated build/test loop, a task that outgrew or did not need its tier, a failing check no rule covered, an instruction that misled. No speculative rewrites, no policy the user did not ask for, and never relax `Engineering Rules`, `Token & Model Optimization` or `Verification`.
- Keep the edit small and reversible: one focused change per finding, existing style, no reformatting, no unrelated settings, and never `.env` or credentials.
- Report it in one line of the final answer, naming the change and its evidence (`config: .opencode/agents/coder.md — added X because the turn hit Y`), or `config: no change` with the reason. The self-tune is never committed or pushed on its own.

## Verification

- The solution lists only a subset of test projects. Check whether each changed component's test project is in `WpfApp4.slnx` and run missing projects directly.
- When adding a runtime dependency to a dynamically loaded module, verify it is copied into the module directory and that the module loads in the running app. A successful build alone did not catch the missing Iced assembly in the PC module.
- Build only the project(s) that own the changed files: `dotnet build <path-to-project.csproj> --nologo -v minimal` (if multi-proc `dotnet build`/`dotnet test` fails silently with 0 errors in the sandbox, pass `-m:1 -nr:false`; if NuGet restore fails on `AppData\Roaming\NuGet\NuGet.Config` access in the sandbox, pass `--no-restore`). MSBuild builds their project references automatically.
- If a shared public contract changes, also build the affected consuming projects; project references do not build reverse dependents.
- Build the full solution only for solution-wide changes (for example `Directory.Build.props`, `Directory.Packages.props`, or `WpfApp4.slnx`) or when the change crosses enough projects that targeted builds would miss integration issues.
- Every production component has a matching `*.Tests.csproj` under `tests/Emulation/`, `tests/Modules/`, `tests/Terminal/`, or the root `tests/` test projects. A single production project may host distinct components (for example the 80386 and 80486 CPU models) and therefore have a separate test project for each; each directly references the implementation project. Cross-component integration tests may reference additional projects.
- Run only the matching test project(s): `dotnet test <path-to-test-project.csproj> --nologo -v minimal`. This builds the selected test project and its project references, then runs every test in that selected project; it does not build or run other test projects. Use `--no-build` only when those projects were already built.
- Assembler tooling (`tools/asm/`): after any change run `python tools/asm/tests/shared/selftest.py` (byte-level, Ophis + C# registry cross-checks) and `python tools/asm/tests/shared/e2etest.py` (CLI end-to-end); both must report 0 failures.
- Run the full solution test command only for broad integration changes or when full-suite verification is needed: `dotnet test WpfApp4.slnx --nologo -v minimal`.
