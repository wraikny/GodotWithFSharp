namespace Integration.Implementation

open System
open Godot
open GodotWithFSharp

/// Shared observations survive a probe node being freed, allowing another live node to inspect disposal order.
type private Counters() =
  static member val Disposed = 0 with get, set
  static member val OrderValid = true with get, set

/// Supplies a non-scalar default whose editor and runtime values must agree in the real engine.
type ExportDefaults =
  static member Offset = Vector2(12.0f, 34.0f)

/// Negative enum value used to catch invalid signed-cast syntax and incorrect Godot default decoding.
type SignedExport =
  | MinusOne = -1

/// Engine probe for default values, repeated tree entry/Ready, and exactly-once final disposal.
/// Exported counters use no-op setters so GDScript can observe state without constructor defaults resetting it.
[<GenerateGodotNode("LifecycleProbe", typeof<Node>, Tool = true)>]
type LifecycleProbeImpl(_node: Node) =
  let mutable enters = 0
  let mutable exits = 0
  let mutable readies = 0
  let mutable disposed = false
  let mutable damage = 0
  interface Impl<Node>

  /// Publishes a renamed, stateful method for GDScript calls and verifies argument/result marshaling.
  [<GenerateGodotMethod("TakeDamage")>]
  member _.AccumulateDamage(amount: int) =
    damage <- damage + amount
    damage

  /// A void method used as a persisted scene signal connection target.
  [<GenerateGodotMethod>]
  member _.OnPulse() = damage <- damage + 1

  /// Lets the engine test observe state after a signal invokes the implementation.
  [<GenerateGodotMethod>]
  member _.GetDamage() = damage

  /// A C# keyword must remain callable under its original published name in Godot.
  [<GenerateGodotMethod("event")>]
  member _.Echo(value: string) = value

  [<Export; GodotExportDefaultProvider(typeof<ExportDefaults>, "Offset")>]
  member val Offset = Vector2.Zero with get, set

  [<Export; GodotExportDefault(-12.5f)>]
  member val NegativeSpeed = 0.0f with get, set

  [<Export; GodotExportDefault(SignedExport.MinusOne)>]
  member val NegativeMode = Unchecked.defaultof<SignedExport> with get, set

  [<Export; GodotExportDefault(-0.0)>]
  member val NegativeZero = 0.0 with get, set

  [<Export; GodotExportDefault(0)>]
  member _.EnterCount
    with get () = enters
    and set (_value: int) = ()

  [<Export; GodotExportDefault(0)>]
  member _.ExitCount
    with get () = exits
    and set (_value: int) = ()

  [<Export; GodotExportDefault(0)>]
  member _.ReadyCount
    with get () = readies
    and set (_value: int) = ()

  [<Export; GodotExportDefault(0)>]
  member _.DisposedCount
    with get () = Counters.Disposed
    and set (_value: int) = ()

  [<Export; GodotExportDefault(true)>]
  member _.OrderValid
    with get () = Counters.OrderValid
    and set (_value: bool) = ()

  [<GenerateGodotOverride("_EnterTree")>]
  member _.Enter() = enters <- enters + 1

  [<GenerateGodotOverride("_ExitTree")>]
  member _.Exit() = exits <- exits + 1

  [<GenerateGodotOverride("_Ready")>]
  member _.Ready() = readies <- readies + 1

  /// Observes final notification before disposal; forwarding after cleanup would invalidate the shared order check.
  [<GenerateGodotOverride("_Notification")>]
  member _.Notify(what: int) =
    if what = int GodotObject.NotificationPredelete then
      Counters.OrderValid <- Counters.OrderValid && not disposed

  interface IDisposable with
    member _.Dispose() =
      if disposed then
        failwith "Dispose was called twice."

      disposed <- true
      Counters.Disposed <- Counters.Disposed + 1

/// Would add an unmistakable counter increment if the generator incorrectly disposed a borrowed implementation.
[<GenerateGodotNode("BorrowedProbe", typeof<Node>, DisposeImplementation = false)>]
type BorrowedProbeImpl(_node: Node) =
  interface Impl<Node>

  interface IDisposable with
    member _.Dispose() =
      Counters.Disposed <- Counters.Disposed + 100

/// Supplies an incompatible typed marker for a negative runtime lookup.
type private Expected2DImpl() =
  interface Impl<Node2D>

/// Stable implementation object for identity and single-getter-read assertions.
type private CountingImpl() =
  interface Impl<Node>

/// Handwritten runtime contract whose getter counts reads, exposing accidental repeated implementation access.
type private CountingRuntimeNode() =
  inherit Node()
  let impl = CountingImpl()
  member val Reads = 0 with get, set
  member _.Expected = impl

  interface RuntimeObject<Node, CountingImpl> with
    member this.Impl =
      this.Reads <- this.Reads + 1
      impl

/// Publishes one GDScript-readable result for engine-only lookup and scene-instantiation checks.
[<GenerateGodotNode("HelperProbe", typeof<Node>)>]
type HelperProbeImpl(node: Node) =
  let mutable valid = false
  interface Impl<Node>

  [<Export; GodotExportDefault(false)>]
  member _.Valid
    with get () = valid
    and set (_value: bool) = ()

  /// Runs in Ready so node paths are meaningful; checks missing/wrong/freed nodes, identity, getter counts,
  /// and required-lookup failures, then invokes the dedicated scene and exception-path checks.
  [<GenerateGodotOverride("_Ready")>]
  member this.Check() =
    let plain = new Node2D(Name = "Plain")
    node.AddChild plain
    use selfPath = new NodePath(string node.Name)

    valid <-
      Option.isNone (plain.TryGetImpl<HelperProbeImpl>())
      && Option.isNone (node.TryGetNodeImpl<HelperProbeImpl> "Missing")
      && Option.isNone (node.TryGetRuntimeNode<Node, HelperProbeImpl> "Plain")
      && Option.isNone (node.TryGetRuntimeNode<Node, HelperProbeImpl> "Missing")
      && Option.isNone (node.TryGetRuntimeImpl<Node, HelperProbeImpl> "Plain")
      && Option.isNone (node.TryGetRuntimeNode<Node2D, Expected2DImpl> ".")
      && Option.isNone (node.TryGetImpl<BorrowedProbeImpl>())
      && obj.ReferenceEquals(this, node.GetParent().GetRuntimeImpl<Node, HelperProbeImpl> selfPath)
      && obj.ReferenceEquals(node, node.GetParent().GetRuntimeNode<Node, HelperProbeImpl> selfPath)

    let counted = new CountingRuntimeNode(Name = "Counted")
    node.AddChild counted

    let queries =
      [ fun () -> obj.ReferenceEquals(counted.Expected, counted.GetUnsafeImpl<CountingImpl>())
        fun () ->
          counted.TryGetImpl<CountingImpl>()
          |> Option.exists (fun impl -> obj.ReferenceEquals(impl, counted.Expected))

        fun () -> obj.ReferenceEquals(counted, node.GetRuntimeNode<Node, CountingImpl> "Counted")
        fun () ->
          node.TryGetRuntimeNode<Node, CountingImpl> "Counted"
          |> Option.exists (fun child -> obj.ReferenceEquals(child, counted))

        fun () -> obj.ReferenceEquals(counted.Expected, node.GetRuntimeImpl<Node, CountingImpl> "Counted")
        fun () ->
          node.TryGetRuntimeImpl<Node, CountingImpl> "Counted"
          |> Option.exists (fun impl -> obj.ReferenceEquals(impl, counted.Expected)) ]

    for query in queries do
      counted.Reads <- 0
      let result = query ()
      valid <- valid && result && counted.Reads = 1

    counted.Free()

    try
      node.GetRuntimeNode<Node, HelperProbeImpl> "Plain"
      |> ignore

      valid <- false
    with :? InvalidOperationException ->
      ()

    valid <- RuntimeHelperChecks.run () && valid

    plain.Free()

    valid <-
      valid
      && Option.isNone (plain.TryGetImpl<HelperProbeImpl>())

    use scene = new PackedScene()
    let root = new Node()
    scene.Pack root |> ignore
    root.Free()

    try
      scene.InstantiateWithImpl<Node, HelperProbeImpl>()
      |> ignore

      valid <- false
    with :? InvalidOperationException ->
      ()
