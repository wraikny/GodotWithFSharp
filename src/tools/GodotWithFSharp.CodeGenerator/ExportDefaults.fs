namespace GodotWithFSharp.CodeGenerator

open System
open System.Reflection

/// Reads and validates explicit Export defaults using attribute metadata only.
/// Providers are represented as member references; their getters and methods never run during generation.
module internal ExportDefaults =
  /// Preserves each supported CLR literal's width and floating-point value in the portable default model.
  let private readConstant (value: obj) =
    match value with
    | null -> Ok DefaultConstant.Null
    | :? bool as value -> Ok(DefaultConstant.Boolean value)
    | :? string as value -> Ok(DefaultConstant.String value)
    | :? char as value -> Ok(DefaultConstant.Character value)
    | :? byte as value -> Ok(DefaultConstant.Byte value)
    | :? sbyte as value -> Ok(DefaultConstant.SByte value)
    | :? int16 as value -> Ok(DefaultConstant.Int16 value)
    | :? uint16 as value -> Ok(DefaultConstant.UInt16 value)
    | :? int as value -> Ok(DefaultConstant.Int32 value)
    | :? uint32 as value -> Ok(DefaultConstant.UInt32 value)
    | :? int64 as value -> Ok(DefaultConstant.Int64 value)
    | :? uint64 as value -> Ok(DefaultConstant.UInt64 value)
    | :? float32 as value -> Ok(DefaultConstant.Single value)
    | :? double as value -> Ok(DefaultConstant.Double value)
    | _ -> Error $"Unsupported default constant: {value}."

  let private attribute name (prop: PropertyInfo) =
    prop.GetCustomAttributesData()
    |> Seq.tryFind (fun a -> a.AttributeType.FullName = name)

  /// Unwraps boxed attribute arguments, which metadata-only reflection may expose as nested typed values.
  let rec private unwrap (value: CustomAttributeTypedArgument) =
    match value.Value with
    | :? CustomAttributeTypedArgument as nested -> unwrap nested
    | raw -> raw

  /// Resolves exactly one public static provider of the exported type without evaluating its value.
  let private provider (prop: PropertyInfo) (attr: CustomAttributeData) =
    let typ = attr.ConstructorArguments.[0].Value :?> Type
    let name = attr.ConstructorArguments.[1].Value :?> string

    let flags =
      BindingFlags.Public
      ||| BindingFlags.Static

    if
      isNull typ
      || not typ.IsVisible
      || typ.ContainsGenericParameters
      || String.IsNullOrWhiteSpace name
    then
      Error "Default providers require a public closed type and a member name."
    else
      let properties =
        typ.GetProperties flags
        |> Array.filter (fun p ->
          p.Name = name
          && p.GetIndexParameters().Length = 0
          && not (isNull p.GetMethod)
          && p.GetMethod.IsPublic
          && TypeIdentity.same p.PropertyType prop.PropertyType
        )

      let methods =
        typ.GetMethods flags
        |> Array.filter (fun m ->
          m.Name = name
          && not m.IsGenericMethod
          && m.GetParameters().Length = 0
          && TypeIdentity.same m.ReturnType prop.PropertyType
        )

      if properties.Length + methods.Length <> 1 then
        Error
          $"Default provider '{typ.FullName}.{name}' must be one public static property or parameterless method returning {prop.PropertyType}."
      else
        let memberKind =
          if methods.Length = 1 then
            DefaultProviderMember.Method name
          else
            DefaultProviderMember.Property name

        Ok(StaticProvider(TypeReference.ofType typ, memberKind))

  /// Requires exactly one declaration and validates literal/null compatibility or a static provider signature.
  /// Returns an explanation for GFS020 rather than relying on implementation property initializers.
  let read (prop: PropertyInfo) =
    let constant = attribute "GodotWithFSharp.GodotExportDefault" prop
    let factory = attribute "GodotWithFSharp.GodotExportDefaultProvider" prop

    match constant, factory with
    | None, None ->
      Error "Export requires GodotExportDefault or GodotExportDefaultProvider; defaults must be declared explicitly."
    | Some _, Some _ -> Error "Use exactly one default declaration per Export."
    | None, Some attr -> provider prop attr
    | Some attr, None when attr.ConstructorArguments.Count <> 1 ->
      Error "Use the single-value GodotExportDefault constructor; type converters are not executed during generation."
    | Some attr, None ->
      let raw = unwrap attr.ConstructorArguments.[0]

      let validNull =
        isNull raw
        && not prop.PropertyType.IsValueType

      let validValue =
        not (isNull raw)
        && (prop.PropertyType.IsEnum
            && prop.PropertyType.GetEnumUnderlyingType().FullName = raw.GetType().FullName
            || prop.PropertyType.FullName = raw.GetType().FullName)

      if validNull || validValue then
        readConstant raw |> Result.map Constant
      else
        Error $"GodotExportDefault must match the exported property type {prop.PropertyType}."
