/// Shared temporary-workspace and Roslyn compilation helpers for focused behavioral regressions.
module internal GodotWithFSharp.Test.TestSupport

open System
open System.IO
open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.CSharp
open NUnit.Framework

/// Uses the restored bindings version for consumer projects and engine assertions in the CI matrix.
let godotVersion = typeof<Godot.Node>.Assembly.GetName().Version.ToString 3

/// Runs a test in a unique workspace and removes its files even when an assertion fails.
let withDirectory action =
  let directory =
    Path.Combine(Path.GetTempPath(), "GodotWithFSharp.Tests", Guid.NewGuid().ToString "N")

  Directory.CreateDirectory directory
  |> ignore

  try
    action directory
  finally
    Directory.Delete(directory, true)

/// Uses the running test host's framework references to compile managed fixtures without a restore.
let platformReferences () =
  (AppContext.GetData "TRUSTED_PLATFORM_ASSEMBLIES" :?> string).Split Path.PathSeparator
  |> Array.distinct
  |> Array.map (fun path -> MetadataReference.CreateFromFile path :> MetadataReference)

/// Adds the real Godot/F# contracts for tests that must bind against consumer-facing APIs.
let runtimeReferences () =
  Array.append
    (platformReferences ())
    ([| typeof<Godot.Node>.Assembly.Location
        typeof<GodotWithFSharp.Impl>.Assembly.Location
        typeof<unit>.Assembly.Location |]
     |> Array.map (fun path -> MetadataReference.CreateFromFile path :> MetadataReference))

/// Emits a fixture image, failing immediately with compiler diagnostics if the test input is invalid.
let compile name kind references (sources: string seq) =
  let compilation =
    CSharpCompilation.Create(
      name,
      sources
      |> Seq.map (fun source -> CSharpSyntaxTree.ParseText source),
      references,
      CSharpCompilationOptions kind
    )

  use stream = new MemoryStream()
  let result = compilation.Emit stream
  Assert.That(result.Success, Is.True, String.Join("\n", result.Diagnostics))
  stream.ToArray()

/// Gives each emitted library a unique identity so repeated Assembly.Load calls cannot reuse another fixture.
let library references sources =
  compile
    ("TestInput"
     + Guid.NewGuid().ToString "N")
    OutputKind.DynamicallyLinkedLibrary
    references
    sources
