namespace Integration.Implementation

open System
open System.IO
open Godot
open GodotWithFSharp

/// Implements both typed markers so tests can separate interface compatibility from the actual Node/Node2D type.
type RuntimeHelperImplementation() =
  interface Impl<Node>
  interface Impl<Node2D>

/// State shared with the handwritten Godot script used to exercise scene cleanup.
type RuntimeHelperState =
  static let expected = RuntimeHelperImplementation()
  static let failure = InvalidOperationException "Runtime helper getter sentinel"
  static let mutable mode = "value"
  static let mutable reads = 0
  static let mutable created: Node = null
  static member Expected = expected
  static member Failure = failure
  static member Reads = reads
  static member LastCreated = created
  /// Captures each script-created root so failed instantiation can be checked for native-object release.
  static member Record(node: Node) = created <- node

  /// Selects a value/null/throwing getter and resets its read count for the next assertion.
  static member Configure(value: string) =
    mode <- value
    reads <- 0

  /// Returns a stable implementation, null, or the same sentinel exception while counting getter evaluations.
  static member Read() =
    reads <- reads + 1

    match mode with
    | "null" -> Unchecked.defaultof<RuntimeHelperImplementation>
    | "throw" -> raise failure
    | _ -> expected

/// Engine-only checks for lookup contracts and PackedScene ownership on success and failure.
module RuntimeHelperChecks =
  let private require condition message =
    if not condition then
      failwith message

  /// Distinguishes propagated getter exceptions from fresh validation exceptions of the same CLR type.
  let private throwsSame action =
    try
      action ()
      false
    with :? InvalidOperationException as error ->
      obj.ReferenceEquals(error, RuntimeHelperState.Failure)

  let private rejects action =
    try
      action ()
      false
    with :? InvalidOperationException ->
      true

  /// Uses a real C# Godot script so PackedScene preserves runtime interfaces across instantiation.
  /// Checks null/throwing getters, exact implementation identity, failed-root release, loading, and invalid parents.
  let run () =
    let script = GD.Load<CSharpScript> "res://RuntimeHelperNode.cs"
    use value = script.New()
    let source = value.AsGodotObject() :?> Node
    source.Name <- "Child"
    use scene = new PackedScene()
    require (scene.Pack source = Error.Ok) "Cannot pack the runtime helper scene."
    let parent = new Node()
    parent.AddChild source

    try
      let optionalLookups =
        [ fun () ->
            source.TryGetImpl<RuntimeHelperImplementation>()
            |> Option.isNone
          fun () ->
            parent.TryGetNodeImpl<RuntimeHelperImplementation> "Child"
            |> Option.isNone
          fun () ->
            parent.TryGetRuntimeNode<Node, RuntimeHelperImplementation> "Child"
            |> Option.isNone
          fun () ->
            parent.TryGetRuntimeImpl<Node, RuntimeHelperImplementation> "Child"
            |> Option.isNone ]

      RuntimeHelperState.Configure "null"

      for lookup in optionalLookups do
        require (lookup ()) "A null implementation must be unavailable."

      let requiredLookups =
        [ fun () ->
            source.GetUnsafeImpl<RuntimeHelperImplementation>()
            |> ignore
          fun () ->
            parent.GetNodeImpl<RuntimeHelperImplementation> "Child"
            |> ignore
          fun () ->
            parent.GetRuntimeNode<Node, RuntimeHelperImplementation> "Child"
            |> ignore
          fun () ->
            parent.GetRuntimeImpl<Node, RuntimeHelperImplementation> "Child"
            |> ignore ]

      for lookup in requiredLookups do
        require (rejects lookup) "Required lookup accepted a null implementation."

      for lookup in
        requiredLookups
        @ (optionalLookups
           |> List.map (fun lookup -> fun () -> lookup () |> ignore)) do
        RuntimeHelperState.Configure "throw"
        require (throwsSame lookup) "Lookup must propagate the original getter exception."
        require (RuntimeHelperState.Reads = 1) "Lookup read the throwing getter more than once."

      RuntimeHelperState.Configure "value"
      let root, impl = scene.InstantiateWithImpl<Node, RuntimeHelperImplementation>()
      require (obj.ReferenceEquals(impl, RuntimeHelperState.Expected)) "Scene returned a different implementation."

      require
        (GodotObject.IsInstanceValid root
         && RuntimeHelperState.Reads = 1)
        "Successful scene root must remain live."

      root.Free()

      RuntimeHelperState.Configure "null"

      require
        (rejects (fun () ->
          scene.InstantiateWithImpl<Node, RuntimeHelperImplementation>()
          |> ignore
        ))
        "Scene accepted a null implementation."

      require (not (GodotObject.IsInstanceValid RuntimeHelperState.LastCreated)) "Failed scene root leaked."
      RuntimeHelperState.Configure "throw"

      require
        (throwsSame (fun () ->
          scene.InstantiateWithImpl<Node, RuntimeHelperImplementation>()
          |> ignore
        ))
        "Scene swallowed its getter exception."

      require (not (GodotObject.IsInstanceValid RuntimeHelperState.LastCreated)) "Throwing scene root leaked."
      RuntimeHelperState.Configure "value"

      require
        (rejects (fun () ->
          scene.InstantiateWithImpl<Node2D, RuntimeHelperImplementation>()
          |> ignore
        ))
        "Scene did not validate the actual node type."

      require (not (GodotObject.IsInstanceValid RuntimeHelperState.LastCreated)) "Wrong-type scene root leaked."

      let path =
        "res://.godot/runtime-helper-"
        + Guid.NewGuid().ToString "N"
        + ".tscn"

      try
        require (ResourceSaver.Save(scene, path) = Error.Ok) "Cannot save the test scene."
        let loaded, loadedImpl = GD.LoadNodeWithImpl<Node, RuntimeHelperImplementation> path

        require
          (obj.ReferenceEquals(loadedImpl, RuntimeHelperState.Expected))
          "Loaded scene has the wrong implementation."

        loaded.Free()
      finally
        File.Delete(ProjectSettings.GlobalizePath path)
    finally
      RuntimeHelperState.Configure "value"
      parent.Free()

    let freed = new Node()
    freed.Free()
    let missing: Node = null

    for node in [ missing; freed ] do
      require
        (node.TryGetNodeImpl<RuntimeHelperImplementation> "Child"
         |> Option.isNone)
        "Invalid parent must have no child implementation."

      require
        (node.TryGetRuntimeNode<Node, RuntimeHelperImplementation> "Child"
         |> Option.isNone)
        "Invalid parent must have no typed child."

      require
        (node.TryGetRuntimeImpl<Node, RuntimeHelperImplementation> "Child"
         |> Option.isNone)
        "Invalid parent must have no typed implementation."

    true
