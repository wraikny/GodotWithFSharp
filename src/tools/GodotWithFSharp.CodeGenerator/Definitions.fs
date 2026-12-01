namespace GodotWithFSharp.CodeGenerator

open System

/// One rendered C# script, named relative to its dedicated output directory.
type GeneratedFile = { Name: string; Content: string }

/// Portable type information; definitions never retain loaded assemblies or reflection objects.
type TypeReference =
  /// The return type of a method that produces no value.
  | Void
  /// Qualified namespace/type components, including arguments of each nested generic type.
  | Named of TypeNamePart array
  /// A CLR array; the rank distinguishes vectors from rectangular arrays.
  | Array of TypeReference * rank: int

/// One namespace or type component and the generic arguments belonging to that component.
and TypeNamePart =
  { Name: string
    Arguments: TypeReference array }

/// Converts CLR names into a portable model that can outlive metadata inspection.
module TypeReference =
  /// Builds a qualified name with generic arguments on its final component.
  let named (name: string) arguments =
    let parts =
      name.Split '.'
      |> Microsoft.FSharp.Collections.Array.map (fun part -> { Name = part; Arguments = [||] })

    parts.[parts.Length - 1] <-
      { parts.[parts.Length - 1] with
          Arguments = arguments }

    Named parts

  /// Copies a closed CLR type, preserving array ranks and generic arguments of nested types.
  /// Rejects types that cannot be represented by the generated C# signatures.
  let rec ofType (typ: Type) =
    if typ.FullName = "System.Void" then
      Void
    elif
      typ.IsByRef
      || typ.IsPointer
      || typ.ContainsGenericParameters
    then
      invalidArg "typ" $"Unsupported C# type: {typ}."
    elif typ.IsArray then
      Array(ofType (typ.GetElementType()), typ.GetArrayRank())
    else
      let arguments =
        if typ.IsGenericType then
          typ.GetGenericArguments()
        else
          [||]

      let definition =
        if typ.IsGenericType then
          typ.GetGenericTypeDefinition()
        else
          typ

      let mutable index = 0

      definition.FullName.Split '+'
      |> Microsoft.FSharp.Collections.Array.collect (fun part -> part.Split '.')
      |> Microsoft.FSharp.Collections.Array.map (fun part ->
        let segments = part.Split '`'
        let count = if segments.Length = 1 then 0 else int segments.[1]

        let values =
          arguments
          |> Microsoft.FSharp.Collections.Array.skip index
          |> Microsoft.FSharp.Collections.Array.take count
          |> Microsoft.FSharp.Collections.Array.map ofType

        index <- index + count

        { Name = segments.[0]
          Arguments = values }
      )
      |> Named

/// Attribute literals supported by C# generation; no boxed values escape metadata inspection.
[<RequireQualifiedAccess>]
type DefaultConstant =
  | Null
  | Boolean of bool
  | String of string
  | Character of char
  | Byte of byte
  | SByte of sbyte
  | Int16 of int16
  | UInt16 of uint16
  | Int32 of int
  | UInt32 of uint32
  | Int64 of int64
  | UInt64 of uint64
  | Single of float32
  | Double of double

/// The static member to access when Godot constructs a node or evaluates defaults.
[<RequireQualifiedAccess>]
type DefaultProviderMember =
  /// Read a static property when the generated field initializer runs.
  | Property of name: string
  /// Invoke a parameterless static method when the generated field initializer runs.
  | Method of name: string

/// An Export initializer described without evaluating implementation code in the generator.
type DefaultExpression =
  | Constant of DefaultConstant
  | StaticProvider of declaringType: TypeReference * providerMember: DefaultProviderMember

/// A validated property forwarded to Impl, with Godot editor hints and an explicit default.
type ExportDefinition =
  { Name: string
    Type: TypeReference
    Hint: int
    HintString: string
    Default: DefaultExpression }

/// A generated method signature and the implementation method that receives its arguments.
type ForwardedMethodDefinition =
  {
    Name: string
    /// The implementation method, which may have a different name from the published method.
    ImplementationName: string
    ReturnType: TypeReference
    Parameters: TypeReference array
  }

/// A forwarding signature used to override an existing Godot virtual callback.
type OverrideDefinition = ForwardedMethodDefinition

/// The validated input for one generated node; contains no live reflection objects.
type NodeDefinition =
  {
    Name: string
    Implementation: TypeReference
    BaseType: TypeReference
    Exports: ExportDefinition array
    Overrides: OverrideDefinition array
    /// Explicitly published ordinary methods, distinct from virtual Godot callbacks.
    Methods: ForwardedMethodDefinition array
    /// Whether Godot should run the generated script inside the editor as well as at runtime.
    Tool: bool
    /// The annotation's ownership permission; only disposable implementations can receive cleanup.
    DisposeImplementation: bool
    /// Metadata reports IDisposable; automatic cleanup requires this and DisposeImplementation together.
    ImplementsDisposable: bool
  }

/// A stable GFS code, affected type/member, and explanation for a validation error or warning.
type GenerationDiagnostic =
  { Code: string
    Target: string
    Message: string }

/// Validated definitions and nonfatal diagnostics, detached from reflection contexts.
/// Invalid definitions still raise GenerationException rather than returning partial nodes.
type AnalysisResult =
  { Nodes: NodeDefinition array
    Warnings: GenerationDiagnostic array }

/// Aggregates validation failures so callers can report an entire invalid batch at once.
type GenerationException(diagnostics: GenerationDiagnostic array) =
  inherit
    ArgumentException(
      diagnostics
      |> Microsoft.FSharp.Collections.Array.map (fun d -> $"{d.Code} {d.Target}: {d.Message}")
      |> String.concat "\n"
    )

  /// Gets the structured diagnostics corresponding to the combined exception message.
  member _.Diagnostics = diagnostics
