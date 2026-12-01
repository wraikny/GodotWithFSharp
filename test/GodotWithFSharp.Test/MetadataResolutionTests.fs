/// Checks dependency selection independently of the generator process's already loaded assemblies.
module GodotWithFSharp.Test.MetadataResolutionTests

open System
open System.IO
open NUnit.Framework
open Microsoft.CodeAnalysis
open GodotWithFSharp.CodeGenerator

/// Emits the same simple assembly name with a selected version to make resolver conflicts deterministic.
let private dependency directory version =
  Directory.CreateDirectory directory
  |> ignore

  let path = Path.Combine(directory, "Versioned.Dependency.dll")

  let bytes =
    TestSupport.compile
      "Versioned.Dependency"
      OutputKind.DynamicallyLinkedLibrary
      (TestSupport.platformReferences ())
      [ $"[assembly:System.Reflection.AssemblyVersion(\"{version}\")] public class Dependency {{ }}" ]

  File.WriteAllBytes(path, bytes)
  path

/// Emits a valid annotated input whose constructor need not run during metadata inspection.
let private implementation directory =
  let path = Path.Combine(directory, "Input.dll")

  File.WriteAllBytes(
    path,
    TestSupport.library
      (TestSupport.runtimeReferences ())
      [ """using Godot; using GodotWithFSharp;
    [GenerateGodotNode("MetadataNode", typeof(Node))]
    public class MetadataImpl : Impl<Node> { public MetadataImpl(Node node) { } }""" ]
  )

  path

let private references =
  [ typeof<Godot.Node>.Assembly.Location
    typeof<GodotWithFSharp.Impl>.Assembly.Location
    typeof<unit>.Assembly.Location ]

/// Silently choosing the first same-name DLL makes generation depend on path order. Conflicting versions
/// must produce GFS101 before any output directory is created.
[<Test>]
let ``conflicting reference versions fail with GFS101 before output`` () =
  TestSupport.withDirectory (fun directory ->
    let input = implementation directory
    let first = dependency (Path.Combine(directory, "v1")) "1.0.0.0"
    let second = dependency (Path.Combine(directory, "v2")) "2.0.0.0"
    let output = Path.Combine(directory, "output")

    let error =
      Assert.Throws<GenerationException>(fun () ->
        Metadata.read [ input ] (references @ [ first; second ])
        |> Generator.generateDefinitions "Generated"
        |> Output.write Output.defaults output
        |> ignore
      )

    Assert.That(error.Diagnostics |> Array.map _.Code, Does.Contain "GFS101")
    Assert.That(error.Message, Does.Contain(first).And.Contain second)
    Assert.That(Directory.Exists output, Is.False)
  )

/// Repeated paths and copied identical identities are harmless, while unrelated native DLLs often appear
/// beside Godot inputs. They must not prevent inspection or duplicate the generated node.
[<Test>]
let ``duplicate identical dependencies and unrelated native DLLs do not block metadata`` () =
  TestSupport.withDirectory (fun directory ->
    let input = implementation directory
    let first = dependency (Path.Combine(directory, "original")) "1.0.0.0"
    let copy = Path.Combine(directory, "copy.dll")
    File.Copy(first, copy)
    File.WriteAllText(Path.Combine(directory, "native.dll"), "not a managed assembly")
    let result = Metadata.read [ input; input ] (references @ [ first; copy; first ])
    Assert.That(result |> Array.map _.Name, Is.EqualTo([| "MetadataNode" |] :> obj))
  )

/// Submodule consumers may override NUGET_PACKAGES. Put a required base class only in an isolated cache
/// and resolve it through deps.json in a fresh process, with no adjacent dependency to mask the lookup.
[<Test>]
let ``deps files resolve packages from an isolated NuGet cache`` () =
  TestSupport.withDirectory (fun directory ->
    let packages = Path.Combine(directory, "isolated packages")
    let packagePath = Path.Combine(packages, "versioned.dependency/1.0.0/lib/net8.0")
    let dependency = dependency packagePath "1.0.0.0"
    let input = Path.Combine(directory, "Input.dll")

    let refs =
      Array.append
        (TestSupport.runtimeReferences ())
        [| MetadataReference.CreateFromFile dependency :> MetadataReference |]

    let bytes =
      TestSupport.library
        refs
        [ """using Godot; using GodotWithFSharp;
      [GenerateGodotNode("CachedNode", typeof(Node))]
      public class CachedImpl : Dependency, Impl<Node> { public CachedImpl(Node node) { } }""" ]

    File.WriteAllBytes(input, bytes)

    File.WriteAllText(
      Path.ChangeExtension(input, ".deps.json"),
      """{
      "libraries":{"Versioned.Dependency/1.0.0":{"path":"versioned.dependency/1.0.0"}},
      "targets":{".NETCoreApp,Version=v8.0":{"Versioned.Dependency/1.0.0":{
        "runtime":{"lib/net8.0/Versioned.Dependency.dll":{}},
        "compile":{"lib/net8.0/Versioned.Dependency.dll":{}}
      }}}} """
    )

    let output = Path.Combine(directory, "generated")

    let args =
      [ typeof<NodeDefinition>.Assembly.Location
        "--assembly"
        input
        "--namespace"
        "Generated"
        "--output"
        output ]
      @ (references
         |> List.collect (fun path -> [ "--reference"; path ]))

    let code, message =
      Processes.runWithEnvironment 60000 directory "dotnet" args [ "NUGET_PACKAGES", packages ]

    Assert.That(code, Is.Zero, message)
    Assert.That(File.Exists(Path.Combine(output, "CachedNode.cs")), Is.True)
  )
