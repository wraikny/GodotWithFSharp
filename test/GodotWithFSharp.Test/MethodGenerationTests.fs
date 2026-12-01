/// Checks the opt-in public API bridge independently from virtual callback forwarding.
module GodotWithFSharp.Test.MethodGenerationTests

open System
open System.IO
open System.Reflection
open Microsoft.CodeAnalysis
open NUnit.Framework
open GodotWithFSharp.CodeGenerator

/// Keeps each signature regression inside an otherwise valid implementation contract.
let private input members =
  $"""
using System;
using Godot;
using GodotWithFSharp;
[GenerateGodotNode("MethodNode", typeof(Node))]
public class MethodImpl : Impl<Node> {{
    public MethodImpl(Node node) {{ }}
    {members}
}}
"""

/// Exercises both void and returning signatures, including packed arrays and generic Godot containers.
let supportedMethods () =
  [ "void", "", ""
    "int", "int value", "return value;"
    "string", "string value", "return value;"
    "Godot.Vector2", "Godot.Vector2 value", "return value;"
    "Godot.Node", "Godot.Node value", "return value;"
    "byte[]", "byte[] value", "return value;"
    "Godot.Collections.Array<int>", "Godot.Collections.Array<int> value", "return value;"
    "Godot.Collections.Dictionary<string, int>", "Godot.Collections.Dictionary<string, int> value", "return value;"
    "Godot.PropertyHint", "Godot.PropertyHint value", "return value;"
    "double", "int left, double right", "return left + right;" ]
  |> List.map (fun (result, parameters, body) -> TestCaseData(result, parameters, body))

/// Compilation proves the portable signature renders valid public C# while unrelated members stay private to Impl.
[<TestCaseSource(nameof supportedMethods)>]
let ``published methods generate compilable public wrappers`` (result: string) (parameters: string) (body: string) =
  let bytes =
    TestSupport.library
      (TestSupport.runtimeReferences ())
      [ input
          $"[GenerateGodotMethod(\"Published\")] public {result} Execute({parameters}) {{ {body} }} public void InternalOnly() {{ }}" ]

  let assembly = Assembly.Load bytes
  let definitions = Analysis.analyzeTypes [ assembly.GetType("MethodImpl", true) ]

  let method =
    definitions.[0].Methods
    |> Array.exactlyOne

  Assert.That(method.Name, Is.EqualTo "Published")
  Assert.That(method.ImplementationName, Is.EqualTo "Execute")
  let generated = Generator.generateDefinitions "Generated" definitions
  Assert.That(generated.[0].Content, Does.Contain "Impl.Execute(")
  Assert.That(generated.[0].Content, Does.Not.Contain "InternalOnly")

  let references =
    Array.append (TestSupport.runtimeReferences ()) [| MetadataReference.CreateFromImage bytes :> MetadataReference |]

  TestSupport.library references (generated |> Array.map _.Content)
  |> ignore

/// Unsupported signatures must fail before output, including signatures C# accepts but Godot cannot marshal.
let invalidMethods () =
  [ "GFS021", "[GenerateGodotMethod] private void Hidden() {}"
    "GFS021", "[GenerateGodotMethod] public static void Static() {}"
    "GFS021", "[GenerateGodotMethod] public void Generic<T>() {}"
    "GFS021", "[GenerateGodotMethod] public void Reference(ref int value) {}"
    "GFS021", "[GenerateGodotMethod] public void Output(out int value) { value = 0; }"
    "GFS021", "[GenerateGodotMethod] public void Optional(int value = 0) {}"
    "GFS022", "[GenerateGodotMethod] public object Unsupported(object value) => value;"
    "GFS022", "[GenerateGodotMethod] public System.Threading.Tasks.Task Async() => null;"
    "GFS023", "[GenerateGodotMethod(\"Impl\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"get_Impl\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"set_Impl\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"MethodNode\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"MethodName\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"GetGodotMethodList\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"QueueFree\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod(\"_Ready\")] public void Conflict() {}"
    "GFS023", "[GenerateGodotMethod] public void Same() {} [GenerateGodotMethod] public void Same(int value) {}"
    "GFS023",
    "[GenerateGodotMethod(\"Same\")] public void First() {} [GenerateGodotMethod(\"Same\")] public void Second() {}"
    "GFS023",
    "[Export, GodotExportDefault(0)] public int Value { get; set; } [GenerateGodotMethod(\"Value\")] public void Conflict() {}"
    "GFS023",
    "[GenerateGodotMethod(\"_godotExport_Value\")] public void Conflict() {} [Export, GodotExportDefault(0)] public int Value { get; set; }"
    "GFS023",
    "[GenerateGodotMethod(\"get_Value\")] public int Conflict() => 0; [Export, GodotExportDefault(0)] public int Value { get; set; }"
    "GFS023",
    "[GenerateGodotMethod(\"set_Value\")] public void Conflict(int value) {} [Export, GodotExportDefault(0)] public int Value { get; set; }"
    "GFS024", "[GenerateGodotMethod, GenerateGodotOverride(\"_Ready\")] public void Both() {}"
    "GFS001", "[GenerateGodotMethod(\"invalid-name\")] public void Invalid() {}" ]
  |> List.map (fun (code, members) -> TestCaseData(code, members))

[<TestCaseSource(nameof invalidMethods)>]
let ``invalid public bridges fail before any output is written`` (code: string) (members: string) =
  let bytes = TestSupport.library (TestSupport.runtimeReferences ()) [ input members ]
  let assembly = Assembly.Load bytes

  TestSupport.withDirectory (fun directory ->
    let output = Path.Combine(directory, "generated")

    let error =
      Assert.Throws<GenerationException>(fun () ->
        Generator.generateTypes "Generated" [ assembly.GetType("MethodImpl", true) ]
        |> Output.write Output.defaults output
        |> ignore
      )

    Assert.That(error.Diagnostics |> Array.map _.Code, Does.Contain code)
    Assert.That(Directory.Exists output, Is.False)
  )

/// Private ancestor declarations are absent from GetMethods on a descendant unless explicitly walked.
[<Test>]
let ``private inherited published attributes are diagnosed`` () =
  let source =
    """
using Godot; using GodotWithFSharp;
public class Parent { [GenerateGodotMethod] private void Hidden() {} }
[GenerateGodotNode("ChildNode", typeof(Node))]
public class Child : Parent, Impl<Node> { public Child(Node node) {} }
"""

  let assembly =
    Assembly.Load(TestSupport.library (TestSupport.runtimeReferences ()) [ source ])

  let error =
    Assert.Throws<GenerationException>(fun () ->
      Analysis.analyzeTypes [ assembly.GetType("Child", true) ]
      |> ignore
    )

  Assert.That(error.Diagnostics |> Array.map _.Code, Does.Contain "GFS021")

/// Metadata inspection must preserve renamed/keyword methods without running implementation constructors.
[<Test>]
let ``metadata public bridge definitions survive context disposal`` () =
  let bytes =
    TestSupport.library
      (TestSupport.runtimeReferences ())
      [ input
          "[GenerateGodotMethod] public int @event(int value) => value; [GenerateGodotMethod(null)] public void DefaultName() {}" ]

  TestSupport.withDirectory (fun directory ->
    let path = Path.Combine(directory, "Input.dll")
    File.WriteAllBytes(path, bytes)

    let definitions =
      Metadata.read
        [ path ]
        [ typeof<Godot.Node>.Assembly.Location
          typeof<GodotWithFSharp.Impl>.Assembly.Location
          typeof<unit>.Assembly.Location ]

    let code = (Generator.generateDefinitions "Generated" definitions).[0].Content
    Assert.That(code, Does.Contain "public global::System.Int32 @event(")
    Assert.That(code, Does.Contain "return Impl.@event(arg0);")
    Assert.That(code, Does.Contain "public void DefaultName()")
  )

/// Execute wrappers with a managed Node double: this proves forwarding/return/exception semantics without native Godot.
[<Test>]
let ``public wrappers use the same implementation and preserve exceptions`` () =
  let typ = TypeReference.named "System.Int32" [||]

  let definition =
    { Name = "Bridge"
      Implementation = TypeReference.named "Implementation" [||]
      BaseType = TypeReference.named "Godot.Node" [||]
      Exports = [||]
      Overrides = [||]
      Methods =
        [| { Name = "Add"
             ImplementationName = "Accumulate"
             ReturnType = typ
             Parameters = [| typ |] }
           { Name = "Fail"
             ImplementationName = "Fail"
             ReturnType = Void
             Parameters = [||] } |]
      Tool = false
      DisposeImplementation = false
      ImplementsDisposable = false }

  let support =
    """
namespace Godot { public class Node {} }
namespace GodotWithFSharp { public interface RuntimeObject<N, I> { I Impl { get; } } }
public class Implementation {
  private int total;
  public Implementation(Godot.Node node) {}
  public int Accumulate(int value) => total += value;
  public void Fail() => throw new System.InvalidOperationException("original");
}
"""

  let generated =
    (Generator.generateDefinitions "Generated" [| definition |]).[0].Content

  let assembly =
    Assembly.Load(TestSupport.library (TestSupport.platformReferences ()) [ support; generated ])

  let bridge = assembly.GetType("Generated.Bridge", true)
  let instance = Activator.CreateInstance bridge

  let add value =
    bridge.GetMethod("Add").Invoke(instance, [| box value |]) :?> int

  Assert.That(add 3, Is.EqualTo 3)
  Assert.That(add 4, Is.EqualTo 7)

  let error =
    Assert.Throws<TargetInvocationException>(fun () ->
      bridge.GetMethod("Fail").Invoke(instance, [||])
      |> ignore
    )

  Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>())
  Assert.That(error.InnerException.Message, Is.EqualTo "original")
