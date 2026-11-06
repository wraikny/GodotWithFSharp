module GodotWithFSharp.Test.ExportValidationTests

open System
open System.Reflection
open Microsoft.CodeAnalysis
open NUnit.Framework
open GodotWithFSharp.CodeGenerator

let private input property providers =
  $"""
using System;
using Godot;
using GodotWithFSharp;
public class Providers {{ {providers} }}
[GenerateGodotNode("ExportNode", typeof(Node))]
public class ExportImpl : Impl<Node> {{
  public ExportImpl(Node node) {{ }}
  {property}
}}
"""

let supportedExports () =
  [ "int", "0"
    "string", "null"
    "Godot.Vector2", "default"
    "Godot.PropertyHint", "Godot.PropertyHint.Range"
    "Godot.Node2D", "null"
    "byte[]", "new byte[0]"
    "Godot.Vector2[]", "new Godot.Vector2[0]"
    "Godot.Node[]", "new Godot.Node[0]"
    "Godot.Collections.Array<int>", "null"
    "Godot.Collections.Dictionary<string, Godot.Vector2>", "null" ]
  |> List.map (fun (typ, value) -> TestCaseData(typ, value))

[<TestCaseSource(nameof supportedExports)>]
let ``supported exports generate compilable CSharp with valid defaults`` (typ: string) (value: string) =
  let source =
    input
      $"[Export, GodotExportDefaultProvider(typeof(Providers), nameof(Providers.Value))] public {typ} Value {{ get; set; }}"
      $"public static {typ} Value => {value};"

  let bytes = TestSupport.library (TestSupport.runtimeReferences ()) [ source ]
  let assembly = Assembly.Load bytes
  let definitions = Analysis.analyzeTypes [ assembly.GetType("ExportImpl", true) ]
  Assert.That(definitions.Length, Is.EqualTo 1)
  let generated = Generator.generateDefinitions "Generated" definitions

  let references =
    Array.append (TestSupport.runtimeReferences ()) [| MetadataReference.CreateFromImage bytes :> MetadataReference |]

  TestSupport.library references (generated |> Array.map _.Content)
  |> ignore

let invalidProviders () =
  [ "Missing", "", "Value", ""
    "WrongType", "public static string Value => null;", "Value", ""
    "Private", "private static int Value => 0;", "Value", ""
    "Instance", "public int Value => 0;", "Value", ""
    "GenericMethod", "public static int Value<T>() => 0;", "Value", ""
    "Parameters", "public static int Value(int x) => x;", "Value", ""
    "EmptyName", "public static int Value => 0;", "", ""
    "BothAttributes", "public static int Value => 0;", "Value", ", GodotExportDefault(0)" ]
  |> List.map (fun (label, members, name, extra) ->
    TestCaseData(members, name, extra).SetName("Reject default provider: " + label)
  )

[<TestCaseSource(nameof invalidProviders)>]
let ``invalid default providers are diagnosed before output`` (members: string) (name: string) (extra: string) =
  let source =
    input
      $"[Export, GodotExportDefaultProvider(typeof(Providers), \"{name}\"){extra}] public int Value {{ get; set; }}"
      members

  let assembly =
    Assembly.Load(TestSupport.library (TestSupport.runtimeReferences ()) [ source ])

  let error =
    Assert.Throws<GenerationException>(fun () ->
      Analysis.analyzeTypes [ assembly.GetType("ExportImpl", true) ]
      |> ignore
    )

  Assert.That(
    error.Diagnostics
    |> Array.exists (fun d ->
      d.Code = "GFS020"
      && d.Target.EndsWith ".Value"
    ),
    Is.True
  )

[<TestCase("[Export, GodotExportDefault(0)] public int Value { get; private set; }")>]
[<TestCase("[Export, GodotExportDefault(0)] public static int Value { get; set; }")>]
[<TestCase("[Export, GodotExportDefault(0)] public int this[int index] { get => 0; set { } }")>]
[<TestCase("[Export, GodotExportDefault(0)] public int Value { get; init; }")>]
let ``unsupported export accessors report GFS010`` (property: string) =
  let assembly =
    Assembly.Load(TestSupport.library (TestSupport.runtimeReferences ()) [ input property "" ])

  let error =
    Assert.Throws<GenerationException>(fun () ->
      Analysis.analyzeTypes [ assembly.GetType("ExportImpl", true) ]
      |> ignore
    )

  Assert.That(
    error.Diagnostics
    |> Array.exists (fun d -> d.Code = "GFS010"),
    Is.True
  )

[<TestCase("[GenerateGodotOverride(\"_Ready\")] public static void Ready() { }")>]
[<TestCase("[GenerateGodotOverride(\"_Ready\")] public void Ready<T>() { }")>]
[<TestCase("[GenerateGodotOverride(\"_Process\")] public void Process(ref double delta) { }")>]
let ``unsupported override signatures report GFS012`` (method: string) =
  let assembly =
    Assembly.Load(TestSupport.library (TestSupport.runtimeReferences ()) [ input method "" ])

  let error =
    Assert.Throws<GenerationException>(fun () ->
      Analysis.analyzeTypes [ assembly.GetType("ExportImpl", true) ]
      |> ignore
    )

  Assert.That(
    error.Diagnostics
    |> Array.exists (fun d -> d.Code = "GFS012"),
    Is.True
  )
