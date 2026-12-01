namespace GodotWithFSharp.Test

open System
open Godot
open GodotWithFSharp

/// Negative and control input types, each designed to isolate a generator rule rather than run in Godot.
module InvalidFixtures =
  /// Supplies a private namesake alongside inherited Godot members to distinguish genuine hiding warnings.
  type ExportWarningBase() =
    inherit Node()
    member val private Secret = 0 with get, set

  /// Valid exports that hide different base-member kinds; only accessible names should produce GFS018.
  [<GenerateGodotNode("ShadowingExportsNode", typeof<ExportWarningBase>)>]
  type ShadowingExports(_node: ExportWarningBase) =
    interface Impl<ExportWarningBase>

    [<Export; GodotExportDefault(0)>]
    member val _Notification = 0 with get, set

    [<Export; GodotExportDefault("")>]
    member val Name = "" with get, set

    [<Export; GodotExportDefault(0)>]
    member val NotificationPredelete = 0 with get, set

    [<Export; GodotExportDefault(0)>]
    member val TreeEntered = 0 with get, set

    [<Export; GodotExportDefault(0)>]
    member val Secret = 0 with get, set

  /// A disposable implementation whose borrowed lifetime permits an Export named _Notification with a warning.
  [<GenerateGodotNode("BorrowedShadowingNode", typeof<Node>, DisposeImplementation = false)>]
  type BorrowedShadowing(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()

    [<Export; GodotExportDefault(0)>]
    member val _Notification = 0 with get, set

  /// The generated class name conflicts with the automatic disposal callback.
  [<GenerateGodotNode("_Notification", typeof<Node>)>]
  type AutomaticClassCollision(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()

  /// An Export name conflicts with the callback required for owned disposal.
  [<GenerateGodotNode("AutomaticPropertyCollisionNode", typeof<Node>)>]
  type AutomaticPropertyCollision(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()

    [<Export; GodotExportDefault(0)>]
    member val _Notification = 0 with get, set

  /// The generated class name conflicts with the private disposal guard field.
  [<GenerateGodotNode("_godotImplementationDisposed", typeof<Node>)>]
  type AutomaticFieldCollision(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()

  /// Control case: a borrowed implementation needs no generated notification callback, so its class name is allowed.
  [<GenerateGodotNode("_Notification", typeof<Node>, DisposeImplementation = false)>]
  type BorrowedNotificationName(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()

  /// Declares private annotated members that ordinary inherited reflection lookup would omit.
  type PrivateAnnotatedBase(_node: Node) =
    interface Impl<Node>

    [<Export; GodotExportDefault(0)>]
    member val private Hidden = 0 with get, set

    [<GenerateGodotOverride("_Ready")>]
    member private _.Initialize() = ()

  /// Adds private annotations in the derived class, exercising direct and inherited diagnostics together.
  [<GenerateGodotNode("PrivateMembersNode", typeof<Node>)>]
  type PrivateMembers(node: Node) =
    inherit PrivateAnnotatedBase(node)

    [<Export; GodotExportDefault(0)>]
    member val private Speed = 0 with get, set

    [<GenerateGodotOverride("_Ready")>]
    member private _.Ready() = ()

  /// Closed by tests over many property types to isolate Variant compatibility.
  /// Its null default intentionally remains invalid for value types; this fixture does not prove generation success.
  [<GenerateGodotNode("CompatibilityNode", typeof<Node>)>]
  type GenericExport<'value>(_node: Node) =
    interface Impl<Node>

    [<Export; GodotExportDefault(null)>]
    member val Value = Unchecked.defaultof<'value> with get, set

  /// Valid attribute literals covering CLR widths and enum decoding before values enter the portable model.
  [<GenerateGodotNode("LiteralDefaultsNode", typeof<Node>)>]
  type LiteralDefaults(_node: Node) =
    interface Impl<Node>

    [<Export; GodotExportDefault(null)>]
    member val Text: string = null with get, set

    [<Export; GodotExportDefault(true)>]
    member val Flag = false with get, set

    [<Export; GodotExportDefault('x')>]
    member val Letter = ' ' with get, set

    [<Export; GodotExportDefault(255uy)>]
    member val Byte = 0uy with get, set

    [<Export; GodotExportDefault(-128y)>]
    member val SByte = 0y with get, set

    [<Export; GodotExportDefault(-32768s)>]
    member val Int16 = 0s with get, set

    [<Export; GodotExportDefault(65535us)>]
    member val UInt16 = 0us with get, set

    [<Export; GodotExportDefault(-2147483648)>]
    member val Int32 = 0 with get, set

    [<Export; GodotExportDefault(4294967295u)>]
    member val UInt32 = 0u with get, set

    [<Export; GodotExportDefault(-9223372036854775808L)>]
    member val Int64 = 0L with get, set

    [<Export; GodotExportDefault(18446744073709551615UL)>]
    member val UInt64 = 0UL with get, set

    [<Export; GodotExportDefault(1.25f)>]
    member val Single = 0.0f with get, set

    [<Export; GodotExportDefault(2.5)>]
    member val Double = 0.0 with get, set

    [<Export; GodotExportDefault(PropertyHint.Range)>]
    member val Enum = PropertyHint.None with get, set

  /// Constructible but missing the required typed implementation marker.
  [<GenerateGodotNode("MissingContractNode", typeof<Node>)>]
  type MissingContract(_node: Node) =
    class
    end

  /// Implements the marker but has no constructor accepting the generated node.
  [<GenerateGodotNode("MissingConstructorNode", typeof<Node>)>]
  type MissingConstructor() =
    interface Impl<Node>

  /// An annotated getter without a setter cannot be forwarded as an editable Export.
  [<GenerateGodotNode("ReadOnlyNode", typeof<Node>)>]
  type ReadOnlyExport(_node: Node) =
    interface Impl<Node>

    [<Export>]
    member _.Speed = 1.0

  /// Requests an implicit callback name that has no matching virtual Godot method.
  [<GenerateGodotNode("InvalidOverrideNode", typeof<Node>)>]
  type InvalidOverride(_node: Node) =
    interface Impl<Node>

    [<GenerateGodotOverride>]
    member _.MissingVirtualMethod() = ()

  /// Uses the implementation property name as the generated class name, which C# cannot support.
  [<GenerateGodotNode("Impl", typeof<Node>)>]
  type ReservedClassName(_node: Node) =
    interface Impl<Node>

  /// Uses an explicit nonexistent Godot target to test diagnostic target/implementation naming.
  [<GenerateGodotNode("InvalidNamedNode", typeof<Node>)>]
  type InvalidNamedOverride(_node: Node) =
    interface Impl<Node>

    [<GenerateGodotOverride("MissingVirtualMethod")>]
    member _.Update() = ()

  /// Names a real Godot callback but deliberately supplies the wrong parameter type.
  [<GenerateGodotNode("MismatchedNamedNode", typeof<Node>)>]
  type MismatchedNamedOverride(_node: Node) =
    interface Impl<Node>

    [<GenerateGodotOverride("_Process")>]
    member _.Update(_delta: int) = ()

  /// Two implementation methods request the same generated callback signature.
  [<GenerateGodotNode("DuplicateOverrideNode", typeof<Node>)>]
  type DuplicateOverrides(_node: Node) =
    interface Impl<Node>

    [<GenerateGodotOverride>]
    member _._Ready() = ()

    [<GenerateGodotOverride("_Ready")>]
    member _.OnReady() = ()

  /// An explicitly empty callback name must fail identifier validation instead of falling back to the method name.
  [<GenerateGodotNode("EmptyOverrideNode", typeof<Node>)>]
  type EmptyOverrideName(_node: Node) =
    interface Impl<Node>

    [<GenerateGodotOverride("")>]
    member _.OnReady() = ()

  /// A requested override has the same name as the generated class.
  [<GenerateGodotNode("_Ready", typeof<Node>)>]
  type ClassCollision(_node: Node) =
    interface Impl<Node>

    [<GenerateGodotOverride("_Ready")>]
    member _.OnReady() = ()

  /// A requested override and an Export compete for the same generated member name.
  [<GenerateGodotNode("PropertyCollisionNode", typeof<Node>)>]
  type PropertyCollision(_node: Node) =
    interface Impl<Node>

    [<Export>]
    member val _Ready = 0 with get, set

    [<GenerateGodotOverride("_Ready")>]
    member _.OnReady() = ()

  /// A DateTime property exercises rejection of types outside Godot Variant compatibility.
  [<GenerateGodotNode("UnsupportedExportNode", typeof<Node>)>]
  type UnsupportedExport(_node: Node) =
    interface Impl<Node>

    [<Export>]
    member val Value = DateTime.MinValue with get, set

  /// An implementation initializer alone must not be accepted as a Godot editor default.
  [<GenerateGodotNode("MissingDefaultNode", typeof<Node>)>]
  type MissingDefault(_node: Node) =
    interface Impl<Node>

    [<Export>]
    member val Speed = 180.0f with get, set

  /// A string literal declared for a float Export exercises strict default-type matching.
  [<GenerateGodotNode("WrongDefaultNode", typeof<Node>)>]
  type WrongDefault(_node: Node) =
    interface Impl<Node>

    [<Export; GodotExportDefault("wrong")>]
    member val Speed = 180.0f with get, set

  /// Throws if evaluated, proving generation can inspect a provider without calling it.
  type ExplodingDefaultProvider =
    static member Value: float32 = failwith "Default providers must not run in the generator."

  /// A valid provider declaration whose value must remain deferred until node/default evaluation.
  [<GenerateGodotNode("MetadataOnlyDefaultNode", typeof<Node>)>]
  type MetadataOnlyDefault(_node: Node) =
    interface Impl<Node>

    [<Export; GodotExportDefaultProvider(typeof<ExplodingDefaultProvider>, "Value")>]
    member val Speed = 0.0f with get, set

  /// Combines tool mode, explicit notification forwarding, and automatic owned disposal for syntax checks.
  [<GenerateGodotNode("OwnedNode", typeof<Node>, Tool = true)>]
  type OwnedImplementation(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()

    [<GenerateGodotOverride("_Notification")>]
    member _.Notify(_what: int) = ()

  /// Disposable control case with automatic cleanup explicitly disabled.
  [<GenerateGodotNode("BorrowedNode", typeof<Node>, DisposeImplementation = false)>]
  type BorrowedImplementation(_node: Node) =
    interface Impl<Node>

    interface IDisposable with
      member _.Dispose() = ()
