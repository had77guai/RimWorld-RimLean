# RimLean: Exact Order Runtime

![RimLean Preview](About/Preview.png)

English | [简体中文](README.md)

> **Status Notice (v0.7.1 Pre-Release · Hotfix · Open-Source Only, Not Yet on Steam Workshop)**  
> This hotfix addresses major issues uncovered during the first live `v0.7.0` launch (259 mods), most notably 256 active modules mistakenly disabling themselves after startup. It has passed offline unit tests plus synthetic and real Harmony Transpiler harness tests, while **extended in-game save verification is still pending**. Further changes or fixes remain likely during live testing; please avoid relying on this build for irreplaceable long-term saves and always back up your saves.  
> The Steam Workshop release will only follow once testing stabilizes and **`1.0.0`** is ready.

A strict behavior-preserving performance-optimization mod for RimWorld 1.7 featuring **905 independent Harmony patch modules** (covering hot paths such as grids, think trees, pathfinding, rendering, and map generation), with per-module toggles, yield records, and diagnostics export. Only **21 core modules** are enabled by default (others can be toggled individually in Mod Settings). The package also includes **2 optional, default-off vanilla bug-fix modules** (`VBF01` / `VBF02`) that are explicitly marked as non-behavior-equivalent.

## v0.7.1 Hotfix Summary

- **Fixed 256 active modules self-disabling after startup (critical)**: Split Window A (pristine baseline snapshot, preferring on-disk PE IL) from Window B (`AuditAll(true)` snapshot integrity and foreign-patch verification) so Harmony 3 wrapper IL no longer triggers false vanilla-anchor failures after patching.
- **Smart coexistence adjudication engine for unknown mods**: Added `SafeIlReader`, `OriginalIlSource`, `ForeignPatchProfiler`, and `CoexistPolicy`; populated the full `905/905` module archetype registry (`28` deep-review modules kept strictly conservative); wired `75` disk-verified unique local instruction anchors (`18` risk-stripped modules remain whole-method guarded); closed the `Conditional` in-place verification gap; tightened `OwnsGeneratedAssembly` to exact module ownership; and made registry initialization thread-safe.
- **Fixed live and static defects**: Fixed the `SettingsUI` static-constructor translation error, `G9141`/`G9232` local-index conversion throws causing silent no-ops, `G2438` `Ldc_I4_S` safe unboxing, and migrated `47` bare-stepping IL scanners to `SafeIlReader`; added exception reporting to `10` silent-fallback transpilers; added hook-binding data rows for `4` modules in `ConflictEngine`; moved `RuntimeGC fork` from the hard exclusion list to a neutral notice; and deferred the conflict popup until `Find.WindowStack` is ready.
- **Label & localization fixes**: Updated `38` stale or contradictory retired/no-target module labels across all 8 languages (16 XMLs, unchanged key sets; modules kept until post-test pruning) and fixed text/unit-order mistakes in `G1012`, `G1858`, and `G9040`.
- **Verification note**: `v0.7.1` builds with `/warnaserror+` (0 errors, 0 warnings) and passes offline core-wiring tests (30/30), real Harmony Transpiler Window B tests (4/4), and regression suites (348 passed / 0 failed). Extended in-game save verification is still pending; back up saves before testing.

## Highlights

- **Strict behavioral equivalence (default track)**: Core optimizations eliminate redundant work and allocations without throttling simulation, altering gameplay, or shifting RNG semantics. The 2 optional vanilla bug fixes (`VBF01` / `VBF02`) are disabled by default and clearly labeled as non-equivalent.
- **Save-safe design**: Static audit confirms zero custom save data nodes written to `.rws` saves (backing up saves is still recommended).
- **Transparent diagnostics & log control**: Conflict detection dialog, per-module status UI, diagnostic export, and 8 built-in languages. Diagnostic and exception logs are consolidated under `Config\RimLeanLogs\` (8 MB per-file cap, up to 8 retained session files, with visible path/size readout, open folder, one-click clear, and custom directory settings) and produce no routine spam when no errors occur.
- **Dependencies & compatibility**: Requires Harmony for RimWorld 1.7 (`brrainz.harmony`); compatible with Combat Extended; warns when incompatible performance mods are detected.

## About the Rename

Early development used the working name `RimPerf`. After discovering an existing third-party mod with a similar name, the project was renamed to **RimLean** (`astra.rimlean`).  
A few remaining references to the old string exist solely as immutable external compatibility identifiers (such as `Dreadarm.RimPerf` in the incompatible-mod exclusion list). All source code in this repository is original.

## Development Disclosure, Engineering Discipline & Credits

The vast majority of execution work in this project (code review, patch authoring, static testing, documentation and more) was carried out autonomously by AI agents. The author's own role is architecture and workflow design, quality-bar ownership and trade-off decisions, multi-model resource scheduling, final release sign-off, and subsequent in-game verification.

We understand why players and maintainers are skeptical of low-effort "AI slop" mods. Rather than asking for blind trust, this project relies on verifiable engineering gates instead of single-pass generation:

- **Strict compilation & real-assembly verification**: The full repository must build under `/warnaserror+` (0 errors, 0 warnings). Target signatures and IL patches are checked against the real RimWorld 1.7 assemblies and fail-closed to vanilla behavior on mismatch.
- **Isolated host loading & forced JIT gate (`v0.7.0` baseline)**: Every module is exercised in a headless isolated host covering load-time self-checks, `Harmony` patching, and forced JIT compilation (**1,535** inspected replacement paths, `invalid_il=0`), backed by **3 synthetic negative controls** (missing `ret`, stack underflow) to prove the gate itself actually catches bad IL.
- **Independent blind cross-review (no reused reviewers)**: After each stage, **3 independent read-only reviewers** who did not write the code inspect the deliverables using **identical review prompts**. Whenever a real blocking defect is found and fixed, **a brand-new set of reviewers** must re-verify the stage so prior context bias cannot carry over.
- **Real bugs caught before release (`v0.7.0` review cycle)**: This deliberately strict pipeline caught and eliminated subtle defects that pass casual inspection, including: **776** diagnostic slot constants shifted by `+1` (which silently disabled runtime telemetry), a missing brace in a transpiler helper that biased weighted selection alongside an inverted filter condition and an RNG branch-model mismatch, a boxed-enum `ReferenceEquals` bug causing permanent cache misses, **39** retired/disabled module descriptions overclaiming active gains, and legacy retired IDs left in the default-enabled list.
- **Trimming by measurement, not inflating module counts**: `0.7.x` remains a pre-release series. Once live profiling data from heavily modded saves is collected, zero-hit, noise-level, or RyuJIT-redundant micro-optimizations will be pruned ahead of `1.0.0`, paired with reproducible benchmarks.

Special thanks go to providers such as MiniMax, OpenCode Go, WorkBuddy, and Zcode for the large volumes of low-cost Flash model capacity that made rigorous review and iteration at this scale possible.

## Content & Privacy Boundaries

- Contains only our own C# source code, build configuration, localization XMLs, and mod metadata.
- Does **not** contain decompiled RimWorld source code, IL excerpts, internal audit reports, ledgers, or `Docs/`.
- The local private handshake secret constant in `Source/Core.cs` has been stripped to an empty string for the public repository (compilation is unaffected; the handshake branch safely returns `false` when empty).
- Comments and player-facing strings in `Source/` have been scrubbed during export and review (a few functional numeric constants such as compiler hash multipliers remain untouched).

## Languages

Localization files live under `1.7/Languages/<Lang>/Keyed/*.xml` (aligned with `LoadFolders.xml`'s `<v1.7><li>1.7</li></v1.7>`) in 8 languages: Simplified Chinese (default fallback), Traditional Chinese, English, Japanese, Korean, French, German, and Russian.

## Build (One Command)

Dependencies:
- RimWorld 1.7 installation directory (with `Assembly-CSharp.dll`, `UnityStubs.dll`, and `System.*.dll`)
- `0Harmony.dll` from Harmony 3 for RimWorld 1.7
- Roslyn `csc.exe` (VS BuildTools / Visual Studio / .NET SDK)

```powershell
# Option 1: parameters
pwsh -File ./build.ps1 -RimWorldDir "C:\Path\To\RimWorld" -HarmonyDll "C:\Path\To\0Harmony.dll" -Out "./1.7/Assemblies/RimLean17.dll"

# Option 2: environment variables
$env:RIMWORLD_DIR = "C:\Path\To\RimWorld"
$env:HARMONY_DLL  = "C:\Path\To\0Harmony.dll"
pwsh -File ./build.ps1
```

`build.ps1` fills placeholders in `build-17.rsp.template` and invokes `csc` with `/warnaserror+` (0 errors, 0 warnings required). `build-17.appconfig` redirects netstandard 2.0 references from `0Harmony` to 2.1.0.0 in the RimWorld 1.7 root.

## Contributing

The main branch is reviewed and merged solely by the maintainer (`had77guai`) via Pull Requests. See [CONTRIBUTING.md](CONTRIBUTING.md) for details.

## License

- [LICENSE.txt](LICENSE.txt): **MIT License** (`Copyright (c) 2026 had77guai`). You are free to study, fork, or continue maintaining your own derivative repository provided copyright and license notices are retained.
- [0Harmony-LICENSE.txt](0Harmony-LICENSE.txt): MIT license text and attribution for Harmony (`0Harmony`).
- Personal stance: The author does not support Anthropic as a company; this personal stance does not affect the project's MIT License or anyone's rights to use, fork, or contribute.
