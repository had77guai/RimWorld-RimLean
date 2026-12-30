# RimLean: Exact Order Runtime

![RimLean Preview](About/Preview.png)

English | [简体中文](README.md)

> **Status Notice (v0.7.4 Pre-Release · Open-Source Only, Not Yet on Steam Workshop)**  
> This release completes a two-stage overhaul and bumps the version to 0.7.4: the default-enabled set shrinks to 15 modules, smart presets are fenced by a three-way split, the soft-bypass A/B benchmark and timestamped diagnostics naming are new, and of the 22 stage-2 targets 20 are fixed while 2 are safely disabled. Both mechanical gates were actually run and passed (903/903 module manifest, forced JIT checks over 15,268 assembly-wide methods with 0 invalid instructions). **Extended in-game verification is still pending**, to be run by the maintainer following the single-session benchmark guide; further changes remain likely during live testing, so please back up your saves before testing.  
> The Steam Workshop release will only follow once testing stabilizes and **`1.0.0`** is ready.

A strict behavior-preserving performance-optimization mod for RimWorld 1.7 featuring **903 independent Harmony patch modules** (covering hot paths such as grids, think trees, pathfinding, rendering, and map generation), with per-module toggles, yield records, and diagnostics export. Only **15 core modules** are enabled by default (`M01,M03,M05,M06,M09,N5,N6,N9,F01,R04,R15,R16,R18,R20,R22`; all others can be toggled individually in Mod Settings). Of the former 18, `N3` (moved into the Beta-candidate fence), `R13` (safely disabled), and `R35` (moved into the vanilla bug-fix area) leave the default set. The package also includes **3 optional, default-off vanilla bug-fix modules** (`VBF01` / `VBF02` / `R35`) explicitly marked as non-behavior-equivalent.

## v0.7.4 Release Summary

- **Default set shrinks to 15**: `N3` (moved into the Beta-candidate fence), `R13` (safely disabled), and `R35` (moved into the vanilla bug-fix area) leave the former 18-item default; see the list above for the current 15. Hand-customized configurations are untouched by the migration.
- **Three-way preset fence**: Smart presets skip three fenced sets - 12 pure-meter/observer modules, 3 vanilla bug fixes (`VBF01` / `VBF02` / `R35`, default-off and non-equivalent), and 63 Beta candidates (trade-off approximations/delays/throttles reserved for a future RimLeanBeta). Manual per-module toggling is not affected by this fence.
- **Soft-bypass A/B benchmark**: New benchmark entry in the diagnostics area at the tail of Mod Settings - A/B benchmark about 85 seconds (5 seconds warmup plus two rounds each of full-bypass/full-on at 20 seconds each), category benchmark about 115 seconds (per-category bypass comparisons, empty categories skipped automatically). Modules carrying transpilers cannot be bypassed; they are pinned and listed separately in the results. Outputs are `ab_benchmark_<timestamp>.txt` / `.json` plus `ab_benchmark_latest.txt` / `.json` (timestamp format `yyyyMMdd_HHmmss`), including the pinned/bypassable lists and per-stage statistics.
- **Timestamped diagnostics naming**: Diagnostics export now writes `diagnostic_<timestamp>.txt` (same-second exports get a numeric suffix instead of overwriting) and refreshes `diagnostic_latest.txt`.
- **7 safely disabled modules** (`Validate()` returns the disabling reason; never patched): `R02` (0 hits in 9.68M calls, pure overhead for zero gain), `R13` (0 merges in 89k calls, 100% rejected no-ops), `G2308` (6 hits in 98k tip-region entries and a net-negative reflection hot path), `G_NS018_12` (0 hits in 184k calls, all rejected off the main thread), `G1495` (batch pre-scan skipping disagrees with host removal order and missing-key exception points), `G9009` (host bake-pipeline anchors measured 1/0/0 against the required 1/1/1), `G2296` (only 27% hits in 24.46M live calls; a micro-getter double hook that is pure CPU tax).
- **Stage-2 fix count**: Of 22 targets, 20 are fixed and offline-verified; 2 (`G1495` / `G9009`) are safely disabled.
- **Friction-free hot apply & hit short-circuit**: Large configuration changes (pure reset / preset switch) now apply through a framed progress event instead of freezing a frame, and module unload switched from full-table scans to a single-index precise unpatch; on dual-hook modules a cache hit now writes nothing in the postfix, and with soft-bypass off both hooks are side-effect free.
- **Verification note (figures actually run for this release)**: Both mechanical gates passed for real - 903-module manifest self-check, zero slot drift, and forced JIT legitimacy checks over 15,268 assembly-wide methods with 0 invalid instructions; the stage-2 sweep zeroed dual-hook gating repo-wide (256 modules in the classification ledger, 14 representative modules passing live Harmony-mount fixtures). Extended in-game save verification has not been run yet; back up saves and test following the benchmark guide.

## Highlights

- **Strict behavioral equivalence (default track)**: Core optimizations eliminate redundant work and allocations without throttling simulation, altering gameplay, or shifting RNG semantics. The 3 optional vanilla bug fixes (`VBF01` / `VBF02` / `R35`) are disabled by default and clearly labeled as non-equivalent.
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
