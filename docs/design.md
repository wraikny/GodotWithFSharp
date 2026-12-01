# Design

[Documentation home](../README.md) | [Get Started](get-started.md) | [Build and generation](build-and-generation.md)

## Purpose and boundaries

GodotWithFSharp extracts Godot/F# interop and C# node generation into components that can be reused independently of a game project. Extraction work is scoped to this repository; the original game project is a read-only reference.

F# classes hold behavior and state. Thin generated C# nodes bridge them to Godot's script, export, callback, and explicitly published method infrastructure. Physical scripts are compiled through Godot.NET.Sdk and its own source generators.

## Generation pipeline

```text
Implementation DLLs
    -> MetadataLoadContext inspection
    -> portable node definitions and batch validation
    -> Roslyn syntax trees
    -> C# source files and an ownership manifest
```

`Definitions.fs` holds the portable model. `Metadata.fs` isolates input assembly inspection from the tool's execution context. `Analysis.fs` validates a complete batch before output, and `CSharpSyntax.fs` and `Generator.fs` construct C# syntax with Roslyn's `SyntaxFactory`.

`Generator.generateSyntax` exposes a syntax tree before string conversion. Formatting uses `NormalizeWhitespace` and `ToFullString`. Roslyn is a NuGet dependency of the generator; runtime consumers need the runtime library and their F# implementation.

The CLI and generation API use custom-attribute metadata instead of executing attribute constructors. Default providers are inspected but execute only when Godot evaluates defaults or creates a node.

## Reading the implementation

Start with the portable model, then follow one node through inspection, validation, rendering, and output. Each stage has a separate responsibility:

| Source | Input and responsibility | Result |
| --- | --- | --- |
| [Definitions.fs](../src/tools/GodotWithFSharp.CodeGenerator/Definitions.fs) | Describes names/types, Export defaults, callback mappings, nodes, and diagnostics without retaining reflection objects | Portable definitions shared by analysis and rendering |
| [Metadata.fs](../src/tools/GodotWithFSharp.CodeGenerator/Metadata.fs) | Resolves DLLs and restored dependencies, rejects conflicting identities, and owns the metadata-only context | Analysis results usable after the context is disposed |
| [Analysis.fs](../src/tools/GodotWithFSharp.CodeGenerator/Analysis.fs) | Checks a complete reflected batch for constructibility, Export/override validity, generated-member collisions, and missing abstract callbacks | Valid nodes plus nonfatal warnings, or aggregated errors |
| [ExportDefaults.fs](../src/tools/GodotWithFSharp.CodeGenerator/ExportDefaults.fs) | Validates literal types or static provider signatures without reading property values | A literal or deferred member reference |
| [TypeIdentity.fs](../src/tools/GodotWithFSharp.CodeGenerator/TypeIdentity.fs) | Compares types across runtime and metadata reflection contexts | Identity checks independent of object reference equality |
| [CSharpSyntax.fs](../src/tools/GodotWithFSharp.CodeGenerator/CSharpSyntax.fs) | Handles escaped identifiers, global type names, array/generic syntax, and lossless literal spelling | Roslyn syntax nodes and deterministic C# text |
| [Generator.fs](../src/tools/GodotWithFSharp.CodeGenerator/Generator.fs) | Builds the implementation constructor, Export proxies, callback forwarding, and optional disposal guard | In-memory scripts; generation APIs do not write files |
| [Output.fs](../src/tools/GodotWithFSharp.CodeGenerator/Output.fs) | Checks ownership/content hashes, plans changes, locks writers, and journals file replacements | Protected source updates and recoverable bookkeeping |
| [Program.fs](../src/tools/GodotWithFSharp.CodeGenerator/Program.fs) | Parses CLI paths/options and translates results into exit status and diagnostics | A normal generation run or a read-only plan |
| [Generate.cs](../src/tools/GodotWithFSharp.Build/Generate.cs) | Runs the CLI in a subprocess and maps warnings/errors into MSBuild events | Build success/failure with bounded subprocess lifetime |

`NodeDefinition` is the boundary between analysis and rendering. `DefaultExpression` distinguishes literal data from a provider that runs later. `ForwardedMethodDefinition` holds a published signature and its implementation target; `OverrideDefinition` is its callback-specific alias. `Overrides` requires a matching virtual base method, while `Methods` exposes explicitly selected ordinary methods with unique names and Variant-compatible signatures. Both use the same forwarding renderer. `OutputChanges` describes source files only: changes to the manifest, recovery journal, and lock are internal bookkeeping.

When extending generation, validate new prerequisites in analysis before building syntax. Keep metadata inspection free of implementation execution, preserve exact literal semantics when rendered C# is parsed again, and test actual generated C# compilation when syntax alone cannot establish correctness. See [development and testing](development.md) for the test layers.

Callers constructing `NodeDefinition` records directly must initialize `Methods`; use `[||]` when no ordinary methods are published.

## Runtime contracts

An implementation is constructed once per node. Declared export defaults are then applied to it, followed by Godot's serialized scene values. Scene-dependent initialization uses a forwarded `_Ready` method. Ordinary later assignments are not rewritten into defaults.

Tree callbacks preserve Godot's lifecycle, including reentry and `RequestReady()`. There is no additional initialization callback. An owned `IDisposable` implementation is disposed once at final node deletion, rather than tree exit; the generated callback composes user notifications with cleanup in `finally`. Ownership and tool execution are configurable through node attributes.

Runtime helpers check node validity and implementation contracts. Scene-instantiation failures release the newly created root before raising an exception. See the [runtime API](runtime.md) for usage and constraints.

## Ownership and updates

`Output.fs` manages generation plans, owner/input identity, content hashes, temporary writes, and interrupted-update recovery. Handwritten collisions and manually edited generated sources are rejected. Empty batches, input-set changes, and legacy adoption require explicit options. Godot owns `.uid` files.

Each output directory belongs to one owner and one input batch. All generated files are rendered and validated before writes begin. See [generated file ownership](build-and-generation.md#generated-file-ownership) for operational details.

## Build and configuration boundaries

The Godot C# project references the F# implementation, which references the runtime library. MSBuild builds inputs before generation and adds generated sources before C# compilation. The CLI runs separately from MSBuild and keeps generation available to other build systems.

Consumers share Godot settings through an explicit props file. Internal framework and dependency policy is kept separate from parent project policy. SDK/NuGet version checks, pinned dependencies, project lock files, engine integration tests, and package-install checks make the supported baseline verifiable.

For review, focus on the build connection, export initialization order, lifecycle/disposal, complete-batch validation, and output ownership/recovery. [Development and testing](development.md) maps these contracts to tests and CI.
