# Development and testing

[Documentation home](../README.md) | [Get Started](get-started.md) | [Design](design.md)

Run the commands on this page from the repository root. Use a .NET SDK from major versions 8 through 11 (minimum 8.0.100). The repository's `global.json` selects the latest installed stable SDK starting at that baseline. Projects target `net8.0`; the generator permits runtime major roll-forward. To run the tests on a newer runtime without installing runtime 8, set `DOTNET_ROLL_FORWARD=LatestMajor`, as CI does. Engine tests and the example cover Godot 4.6.2 and 4.7.2 .NET editions.

## Build, test, and format

```shell
dotnet restore GodotWithFSharp.sln --locked-mode
dotnet build GodotWithFSharp.sln --no-restore
dotnet test GodotWithFSharp.sln --no-restore
dotnet tool restore
dotnet fsi build.fsx --target Format.Check
```

`dotnet fsi build.fsx --target Format` formats F# sources and handwritten C# whitespace/encoding. Generated C# is formatted by Roslyn and managed by the output manifest. Build and Test also have FAKE wrappers; append `-- Release` to choose the Release configuration.

| Target | Purpose |
| --- | --- |
| `Build` / `Test` | Build or test the solution |
| `Format` / `Format.Check` | Format or check F# sources and handwritten C# whitespace/encoding |
| `Example.Build` | Build the example through normal Godot/MSBuild generation |
| `Example.Gen` | Build references and generate example scripts without compiling the Godot app |
| `Integration.Build` | Build the engine integration project |
| `Gen` | Forward arguments to the generator CLI |
| `Distribution.Verify` | Build the solution and verify the packaged CLI |

## What the tests cover

| Location | Purpose |
| --- | --- |
| `test/GodotWithFSharp.Test` | Generator validation, syntax, output ownership/recovery, configuration, separate CLI processes, and real C# compilation |
| `test/GodotWithFSharp.Test/Fixtures` | A separately compiled F# input assembly for DLL inspection and generation tests |
| `test/GodotWithFSharp.Integration` | F# implementations, generated C# scripts, and Godot lifecycle/runtime-helper checks |
| [RuntimeIntegration.gd](../test/GodotWithFSharp.Integration/Godot/RuntimeIntegration.gd) | Godot-side runner for export defaults, negative-zero preservation, tree reentry, disposal, and implementation lookup |
| `test/GodotWithFSharp.Test/Godot` | Engine-side checks of example export defaults and serialized scene values |

The standard suite also creates a fresh consumer project to check first-build generation, incremental output, additions/removals, and protection against manual edits.

Focused regression tests are split by contract:

| Test file | Contract |
| --- | --- |
| `ExportValidationTests.fs` | Supported Export types generate compilable C# with valid defaults; invalid providers, accessors, and override signatures produce diagnostics |
| `MethodGenerationTests.fs` | Explicit public methods compile, retain metadata/forwarding semantics, and reject unsupported signatures or conflicting names before output |
| `OutputRecoveryTests.fs` | Mixed transaction recovery, invalid metadata, ownership, case-only renames, and lock contention preserve existing files |
| `MetadataResolutionTests.fs` | Conflicting dependency versions, duplicate references, native DLLs, and an isolated NuGet cache |
| `LifetimeGenerationTests.fs` | Generated notification and disposal behavior, including exceptions and repeated final notifications |
| `BuildTargetTests.fs` / `BuildTaskTests.fs` | Target preconditions, design-time behavior, helper property isolation, subprocess diagnostics, and timeout cleanup |

The timeout test uses the actual 120-second task deadline and verifies that the generator's child process also exits. It intentionally adds about two minutes to a full run. Lifetime exception tests execute generated C# with a managed Node double; real engine notification delivery is covered separately by the Godot tests.

## Reading and documenting tests

Test module comments describe the contract under test. Comments above individual cases explain the failure being prevented, the reason for a fixture or test boundary, and what a successful assertion establishes. Parameterized cases share that explanation above their attributes; their case data supplies the individual variants.

Choose the layer that can prove the behavior:

- Analysis tests check diagnostics before rendering. A test that checks only for the absence of GFS011 establishes Variant type compatibility, not complete generation success.
- Roslyn compilation tests bind generated C# against real contracts. Managed Node doubles isolate literal and disposal control-flow regressions without pretending to exercise the engine.
- Fresh CLI processes reveal dependency-resolution and unintended-execution problems that assemblies already loaded by the test host could hide.
- MSBuild consumers verify generation timing, resolved configurations, diagnostics, and inclusion of new sources in the first build.
- Godot tests verify editor defaults, serialized scene values, native object validity, callback delivery, GDScript calls to public methods, and persisted signal connections. Their F# helper types expose observations that remain readable after a node is freed.

Document declared types, including internal tool types and test fixtures, with a short explanation of what they represent. Give modules a responsibility summary, and explain the purpose and behavior of nontrivial functions.

F# type-extension declarations do not need doc comments; document their extension members instead. Interface implementation members do not need doc comments that repeat the interface contract. Add comments there only when implementation-specific caveats need explanation.

For test fixtures, state the deliberately broken rule or the observation they expose. Small self-explanatory helpers and test cases may omit redundant comments. Keep comments in English and describe the current contract; do not turn them into implementation history or repeat each statement in prose.

## Run Godot engine tests

Set `GODOT_BIN` to the absolute path of the Godot 4.6.2 .NET executable. On Windows, use the console executable:

```powershell
$env:GODOT_BIN = 'C:/Tools/Godot/Godot_v4.6.2-stable_mono_win64_console.exe'
dotnet test GodotWithFSharp.sln --filter TestCategory=Godot
```

With `GODOT_BIN` unset, the engine test is skipped. An invalid path or incompatible engine version fails the test. Run `dotnet test GodotWithFSharp.sln` with the variable set to include engine coverage.

Engine checks cover headless editor import, simple and Vector2 defaults, scene overrides, example movement/reset, tree reentry, RequestReady, final disposal, and implementation lookup. They require successful exit codes and success markers, and reject engine errors or timeouts.

`RuntimeHelperChecks.fs` and the handwritten `RuntimeHelperNode.cs` script also exercise typed scene instantiation and loading, null implementations, getter exceptions, invalid parents, and freeing a newly instantiated root after validation fails.

The F# test harness invokes `res://RuntimeIntegration.gd` with `--script` in the integration project and requires the `RUNTIME_INTEGRATION_OK` marker. This runner covers the runtime contracts above, while `GodotWithFSharp.Test/Godot/ExportDefaults.gd` checks the example's editor defaults and serialized scene values.

## Default-value regression coverage

The ordinary suite compiles generated C# and checks negative numeric constants, negative enum values, and finite fractional defaults. Floating-point assertions compare the IEEE bits as well as numeric equality, including positive and negative zero for both `float32` and `double`. These cases run without NUnit `Explicit` exclusions.

## Verify the CLI package

```shell
dotnet fsi build.fsx --target Distribution.Verify
```

After building, this target packs the CLI, checks that GodotSharp and the runtime library have not been bundled into it, and installs it using a temporary local feed and a separate package cache. The installed tool generates the fixture batch and performs a dry run; generated files must remain unchanged by that dry run. Temporary files are removed on completion.

This verifies local packaging and installation. It does not publish packages to an external feed or register a global tool.

## Dependency maintenance

FSharp.Core is fixed at 8.0.100 in the repository's internal settings. Direct and transitive NuGet dependencies are recorded in project lock files. Godot app locks are configuration-specific because their package sets differ.

When updating a dependency, restore the affected projects and configurations, review their lock-file changes, and verify restoration with `--locked-mode`. Keep the Godot engine, GodotSharp, and Godot.NET.Sdk aligned.

## CI policy

The [Verify workflow](../.github/workflows/verify.yml) uses event filters, a job condition, and a matrix expression in YAML. It replaces the separate legacy CI workflow. There is no scheduled execution or separate JavaScript planner.

| Event | Build configurations |
| --- | --- |
| Push to `master` | All 16 configurations |
| Open, update, reopen, mark ready, or retarget a same-repository PR to `master` | Ubuntu, latest supported .NET SDK (11.0.x), latest supported Godot (4.7.2), provided the PR is open and not a draft |
| Add the `ci:full-matrix` label to an eligible PR | All 16 configurations |
| Create a tag | All 16 configurations, on the tagged commit |
| Other branch pushes, draft/closed PRs, fork PRs, unrelated labels, or tag updates/deletions | No build jobs |

PRs from forks and draft PRs are excluded even when labeled `ci:full-matrix`. A retained label does not turn subsequent pushes into full runs: remove and re-add it to request another full run. The workflow may appear as skipped for excluded PR events, but no runner is started. Changes to a PR's title/body alone do not request a build.

The full matrix covers Windows/Linux x64, the latest SDK in each major version 8, 9, 10, and 11, and Godot 4.6.2/4.7.2. "Latest supported" in normal CI means the highest entries in this maintained compatibility list; a newly released major or Godot version is not added automatically. Each build job installs only its selected SDK into an isolated directory, disables the setup action's extra LTS runtime installation, and checks the selected SDK and runtime majors. `DOTNET_ROLL_FORWARD=LatestMajor` makes the `net8.0` tools, tests, and Godot applications run on that job's runtime. Each job restores locked dependencies, runs formatting and engine tests, builds ExportDebug/ExportRelease, verifies the tool package, and checks for generated-source or lock-file changes. This validates the common `net8.0` build and runtime contract on each major; it does not test every application target framework or deployment platform.

## Contributing with Codex

Follow [AGENTS.md](../AGENTS.md). Before a Codex commit, the user must approve both the complete staged diff and the exact commit message. Changes to either require renewed approval. Include the required co-author trailer with the actual Codex model name.
