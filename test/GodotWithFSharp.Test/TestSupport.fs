module internal GodotWithFSharp.Test.TestSupport

open System
open System.IO
open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.CSharp
open NUnit.Framework

let withDirectory action =
  let directory =
    Path.Combine(Path.GetTempPath(), "GodotWithFSharp.Tests", Guid.NewGuid().ToString "N")

  Directory.CreateDirectory directory
  |> ignore

  try
    action directory
  finally
    Directory.Delete(directory, true)

let platformReferences () =
  (AppContext.GetData "TRUSTED_PLATFORM_ASSEMBLIES" :?> string).Split Path.PathSeparator
  |> Array.distinct
  |> Array.map (fun path -> MetadataReference.CreateFromFile path :> MetadataReference)

let runtimeReferences () =
  Array.append
    (platformReferences ())
    ([| typeof<Godot.Node>.Assembly.Location
        typeof<GodotWithFSharp.Impl>.Assembly.Location
        typeof<unit>.Assembly.Location |]
     |> Array.map (fun path -> MetadataReference.CreateFromFile path :> MetadataReference))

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

let library references sources =
  compile
    ("TestInput"
     + Guid.NewGuid().ToString "N")
    OutputKind.DynamicallyLinkedLibrary
    references
    sources
