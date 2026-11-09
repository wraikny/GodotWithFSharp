namespace GodotWithFSharp.Test.Fixtures

open Godot
open GodotWithFSharp

/// Complex defaults exposed in property and method form to test metadata-only provider references.
type ExportDefaultValues =
  static member Offset = Vector2(12.0f, 34.0f)

  static member CreateOffset() = Vector2(56.0f, 78.0f)

/// Representative valid input in a separate DLL: Exports, escaped literals, renamed callbacks, and a return value.
[<GenerateGodotNode("ExampleNode", typeof<Node>)>]
type ExampleImpl(_node: Node) =
  interface Impl<Node>

  [<Export(PropertyHint.Range, "0,10,0.5,quote\"\\\n\t\u0000")>]
  [<GodotExportDefault(1.0)>]
  member val Speed = 1.0 with get, set

  [<Export>]
  [<GodotExportDefault("")>]
  member val ``event`` = "" with get, set

  [<Export; GodotExportDefaultProvider(typeof<ExportDefaultValues>, "Offset")>]
  member val Offset = Vector2.Zero with get, set

  [<Export; GodotExportDefaultProvider(typeof<ExportDefaultValues>, "CreateOffset")>]
  member val MethodOffset = Vector2.Zero with get, set

  [<Export; GodotExportDefault(PropertyHint.Range)>]
  member val Hint = PropertyHint.None with get, set

  [<GenerateGodotOverride>]
  member _._Ready() = ()

  [<GenerateGodotOverride("_Process")>]
  member _.Update(_delta: double) = ()

  [<GenerateGodotOverride("_GetConfigurationWarnings")>]
  member _.GetWarnings() = [| "Example warning" |]

  /// Unannotated control method that must never appear on the generated node.
  member _.NotForwarded() = ()

/// Uses a C# keyword as the generated class name to verify identifier escaping.
[<GenerateGodotNode("class", typeof<Node2D>)>]
type KeywordImpl(_node: Node2D) =
  interface Impl<Node2D>

/// Unannotated public control type that assembly discovery must ignore.
type PlainImpl() =
  class
  end
