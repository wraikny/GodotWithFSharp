namespace GodotWithFSharp.CodeGenerator

open System
open System.Reflection
open System.Collections.Generic

/// Validates reflected implementation batches and produces portable node definitions plus warnings.
/// All errors are collected before rendering, so invalid nodes cannot leave partially generated output.
module Analysis =
  let private attributeName = "GodotWithFSharp.GenerateGodotNode"
  let private attributes (memberInfo: MemberInfo) = memberInfo.GetCustomAttributesData()

  /// Finds attribute metadata by qualified name without constructing attributes or binding to runtime types.
  let internal attribute name memberInfo =
    attributes memberInfo
    |> Seq.tryFind (fun a -> a.AttributeType.FullName = name)

  let private argument index (attr: CustomAttributeData) = attr.ConstructorArguments.[index].Value

  let private accessibleMethod (method: MethodBase) =
    not (isNull method)
    && (method.IsPublic
        || method.IsFamily
        || method.IsFamilyOrAssembly)

  /// Determines whether a generated subclass can hide a base member, for actionable Export warnings.
  let private accessibleMember (candidate: MemberInfo) =
    match candidate with
    | :? MethodBase as method -> accessibleMethod method
    | :? FieldInfo as field ->
      field.IsPublic
      || field.IsFamily
      || field.IsFamilyOrAssembly
    | :? PropertyInfo as prop ->
      prop.GetAccessors true
      |> Array.exists (fun method -> accessibleMethod method)
    | :? EventInfo as event ->
      [| event.AddMethod; event.RemoveMethod; event.RaiseMethod |]
      |> Array.exists (fun method -> accessibleMethod method)
    | :? Type as typ ->
      typ.IsNestedPublic
      || typ.IsNestedFamily
      || typ.IsNestedFamORAssem
    | _ -> false

  let private memberFlags =
    BindingFlags.Instance
    ||| BindingFlags.Static
    ||| BindingFlags.Public
    ||| BindingFlags.NonPublic
    ||| BindingFlags.FlattenHierarchy

  /// Walks ancestors so diagnostics also see private annotated members omitted by normal reflection lookup.
  let private baseTypes (typ: Type) =
    typ.BaseType
    |> Seq.unfold (fun current ->
      if isNull current then
        None
      else
        Some(current, current.BaseType)
    )

  /// Combines effective properties with inherited private declarations, without duplicating public members.
  let private properties (typ: Type) =
    Array.append
      (typ.GetProperties memberFlags)
      (baseTypes typ
       |> Seq.collect (fun parent ->
         parent.GetProperties(
           memberFlags
           ||| BindingFlags.DeclaredOnly
         )
       )
       |> Seq.filter (fun prop ->
         prop.GetAccessors true
         |> Array.forall _.IsPrivate
       )
       |> Seq.toArray)

  /// Includes inherited private methods so misplaced forwarding attributes cannot silently disappear.
  let private methods (typ: Type) =
    Array.append
      (typ.GetMethods memberFlags)
      (baseTypes typ
       |> Seq.collect (fun parent ->
         parent.GetMethods(
           memberFlags
           ||| BindingFlags.DeclaredOnly
         )
       )
       |> Seq.filter _.IsPrivate
       |> Seq.toArray)

  /// Recognizes the non-generic void/int callback required for automatic final-deletion cleanup.
  let private notificationSignature (method: MethodInfo) =
    let parameters = method.GetParameters()

    method.Name = "_Notification"
    && not method.IsGenericMethod
    && method.ReturnType.FullName = "System.Void"
    && parameters.Length = 1
    && parameters.[0].ParameterType.FullName = "System.Int32"

  /// Reserves disposal members and checks that the base notification callback can actually be overridden.
  let private validateAutomaticMembers name (baseType: Type) autoDispose (memberNames: HashSet<string>) report =
    if autoDispose then
      if memberNames.Contains "_Notification" then
        report
          "GFS015"
          ""
          "Automatic disposal callback '_Notification' conflicts with a generated class or property name."

      if name = "_godotImplementationDisposed" then
        report
          "GFS015"
          ""
          "Automatic disposal field '_godotImplementationDisposed' conflicts with the generated class name."

      if not (isNull baseType) then
        let overridable =
          baseType.GetMethods(
            BindingFlags.Instance
            ||| BindingFlags.Public
          )
          |> Array.exists (fun method ->
            notificationSignature method
            && method.IsVirtual
            && not method.IsFinal
          )

        if not overridable then
          report "GFS017" "" "Automatic disposal requires an overridable public _Notification(int) method."

  /// Checks a CLR ancestry by qualified name, including types loaded into a metadata-only context.
  let rec internal inherits name (typ: Type) =
    not (isNull typ)
    && (typ.FullName = name
        || inherits name typ.BaseType)

  /// CLR scalar names accepted directly by Godot Variant marshalling.
  let private scalars =
    set
      [ "System.Boolean"
        "System.Byte"
        "System.SByte"
        "System.Int16"
        "System.UInt16"
        "System.Int32"
        "System.UInt32"
        "System.Int64"
        "System.UInt64"
        "System.Single"
        "System.Double"
        "System.Char"
        "System.String" ]

  /// Godot value types and non-generic container wrappers with direct Variant representations.
  let private values =
    set
      [ "Godot.Vector2"
        "Godot.Vector2I"
        "Godot.Rect2"
        "Godot.Rect2I"
        "Godot.Vector3"
        "Godot.Vector3I"
        "Godot.Transform2D"
        "Godot.Vector4"
        "Godot.Vector4I"
        "Godot.Plane"
        "Godot.Quaternion"
        "Godot.Aabb"
        "Godot.Basis"
        "Godot.Transform3D"
        "Godot.Projection"
        "Godot.Color"
        "Godot.StringName"
        "Godot.NodePath"
        "Godot.Rid"
        "Godot.Callable"
        "Godot.Signal"
        "Godot.Variant"
        "Godot.Collections.Array"
        "Godot.Collections.Dictionary" ]

  /// CLR array element types mapped to packed Godot arrays; object-derived elements are checked separately.
  let private packedElements =
    set
      [ "System.Byte"
        "System.Int32"
        "System.Int64"
        "System.Single"
        "System.Double"
        "System.String"
        "Godot.Vector2"
        "Godot.Vector3"
        "Godot.Vector4"
        "Godot.Color" ]

  /// Checks the Godot Variant shapes accepted for Exports, distinguishing packed arrays from collections.
  /// This checks type compatibility only; accessor and default-value validation are separate steps.
  let rec internal variantCompatible (typ: Type) =
    if
      typ.IsEnum
      || scalars.Contains typ.FullName
      || values.Contains typ.FullName
      || inherits "Godot.GodotObject" typ
    then
      true
    elif typ.IsArray then
      let element = typ.GetElementType()

      typ.GetArrayRank() = 1
      && (inherits "Godot.GodotObject" element
          || packedElements.Contains element.FullName)
    elif typ.IsGenericType then
      let name = typ.GetGenericTypeDefinition().FullName

      (name = "Godot.Collections.Array`1"
       || name = "Godot.Collections.Dictionary`2")
      && typ.GetGenericArguments()
         |> Array.forall variantCompatible
    else
      false

  /// Checks constructibility, visibility, inheritance, and the implementation's typed node contract.
  /// These are prerequisites for the generated C# constructor and base class to compile.
  let private validateImplementation (typ: Type) (baseType: Type) report =
    if
      isNull baseType
      || not (inherits "Godot.Node" baseType)
      || baseType.IsSealed
      || baseType.ContainsGenericParameters
      || not baseType.IsVisible
    then
      report "GFS004" "" "The generated base type must be a public inheritable Godot Node type."

    if
      not typ.IsClass
      || not typ.IsVisible
      || typ.IsAbstract
      || typ.ContainsGenericParameters
    then
      report "GFS005" "" "Implementation types must be public, concrete and closed classes."

    if not (isNull baseType) then
      if
        not (
          typ.GetInterfaces()
          |> Array.exists (fun i ->
            i.IsGenericType
            && i.GetGenericTypeDefinition().FullName = "GodotWithFSharp.Impl`1"
            && TypeIdentity.same (i.GetGenericArguments().[0]) baseType
          )
        )
      then
        report "GFS006" "" $"Implement Impl<{baseType.FullName}>."

      if
        not (
          typ.GetConstructors()
          |> Array.exists (fun c ->
            let ps = c.GetParameters() in

            ps.Length = 1
            && ps.[0].ParameterType.IsAssignableFrom baseType
          )
        )
      then
        report "GFS007" "" "A public constructor accepting the generated node is required."

      let baseCtor =
        baseType.GetConstructor(
          BindingFlags.Instance
          ||| BindingFlags.Public
          ||| BindingFlags.NonPublic,
          null,
          Type.EmptyTypes,
          null
        )

      if
        isNull baseCtor
        || not (
          baseCtor.IsPublic
          || baseCtor.IsFamily
          || baseCtor.IsFamilyOrAssembly
        )
      then
        report "GFS008" "" "The base node needs an accessible parameterless constructor."

  /// Validates forwarded properties, explicit defaults, and generated field names, then copies Export metadata.
  /// Hiding an accessible base member is a warning; invalid accessors or collisions reject the batch.
  let private analyzeExports (typ: Type) (baseType: Type) (memberNames: HashSet<string>) report warn checkName isValid =
    let exports = ResizeArray<ExportDefinition>()

    for prop in properties typ |> Array.sortBy _.Name do
      match attribute "Godot.ExportAttribute" prop with
      | None -> ()
      | Some export ->
        checkName ("." + prop.Name) prop.Name

        if not (memberNames.Add prop.Name) then
          report "GFS009" ("." + prop.Name) $"Reserved or duplicate property name: {prop.Name}."

        if
          prop.GetIndexParameters().Length <> 0
          || isNull prop.GetMethod
          || isNull prop.SetMethod
          || not prop.GetMethod.IsPublic
          || not prop.SetMethod.IsPublic
          || prop.GetMethod.IsStatic
          || prop.SetMethod.IsStatic
          || prop.SetMethod.ReturnParameter.GetRequiredCustomModifiers()
             |> Array.exists (fun t -> t.FullName = "System.Runtime.CompilerServices.IsExternalInit")
        then
          report "GFS010" ("." + prop.Name) "Exported properties must have public instance get/set accessors."

        if not (variantCompatible prop.PropertyType) then
          report "GFS011" ("." + prop.Name) $"Unsupported Godot Export type: {prop.PropertyType}."

        let defaultValue = ExportDefaults.read prop

        match defaultValue with
        | Error message -> report "GFS020" ("." + prop.Name) message
        | Ok _ -> ()

        let fieldName = "_godotExport_" + prop.Name

        if not (memberNames.Add fieldName) then
          report "GFS015" ("." + prop.Name) $"Generated backing field '{fieldName}' conflicts with another member."

        if isValid () then
          if not (isNull baseType) then
            baseType.GetMember(prop.Name, memberFlags)
            |> Array.tryFind accessibleMember
            |> Option.iter (fun inherited ->
              warn
                "GFS018"
                ("." + prop.Name)
                $"Export hides inherited member '{inherited.DeclaringType.FullName}.{inherited.Name}'. Rename the exported property to avoid hiding a base member."
            )

          let hint =
            if export.ConstructorArguments.Count > 0 then
              Convert.ToInt32(argument 0 export)
            else
              0

          let hintString =
            if export.ConstructorArguments.Count > 1 then
              argument 1 export :?> string
            else
              ""

          exports.Add
            { Name = prop.Name
              Type = TypeReference.ofType prop.PropertyType
              Hint = hint
              HintString = if isNull hintString then "" else hintString
              Default =
                match defaultValue with
                | Ok value -> value
                | Error _ -> failwith "Validated default missing." }

    exports.ToArray()

  /// Matches implementation methods to exact overridable Godot signatures, including renamed callbacks.
  /// Detects duplicate targets and generated-member collisions before producing forwarding definitions.
  let private analyzeOverrides (typ: Type) (baseType: Type) (memberNames: HashSet<string>) report checkName isValid =
    let overrides = ResizeArray<OverrideDefinition>()
    let signatures = HashSet<string>()

    for method in
      methods typ
      |> Array.sortBy (fun m -> m.ToString()) do
      match attribute "GodotWithFSharp.GenerateGodotOverride" method with
      | None -> ()
      | Some overrideAttr ->
        let target =
          if
            overrideAttr.ConstructorArguments.Count = 0
            || isNull (argument 0 overrideAttr)
          then
            method.Name
          else
            argument 0 overrideAttr :?> string

        checkName ("." + method.Name) target
        checkName ("." + method.Name) method.Name

        let ps =
          method.GetParameters()
          |> Array.map _.ParameterType

        if
          not method.IsPublic
          || method.IsStatic
          || method.IsGenericMethod
          || ps
             |> Array.exists (fun p ->
               p.IsByRef
               || p.IsPointer
               || p.ContainsGenericParameters
             )
          || method.ReturnType.IsByRef
          || method.ReturnType.IsPointer
        then
          report
            "GFS012"
            ("." + method.Name)
            "Override implementations must be public instance methods with supported signatures."

        let matched =
          if isNull baseType then
            None
          else
            baseType.GetMethods(
              BindingFlags.Instance
              ||| BindingFlags.Public
            )
            |> Array.tryFind (fun m ->
              m.Name = target
              && m.IsVirtual
              && not m.IsFinal
              && not m.IsGenericMethod
              && TypeIdentity.same m.ReturnType method.ReturnType
              && let bp =
                   m.GetParameters()
                   |> Array.map _.ParameterType in

                 bp.Length = ps.Length
                 && Array.forall2 TypeIdentity.same bp ps
            )

        if Option.isNone matched then
          report
            "GFS013"
            ("." + method.Name)
            $"No matching public virtual Godot method: {target} (implementation: {method.Name})."

        let signature =
          target
          + "("
          + (ps
             |> Array.map _.FullName
             |> String.concat ",")
          + ")"

        if not (signatures.Add signature) then
          report "GFS014" ("." + method.Name) $"Duplicate override target: {target}."

        if memberNames.Contains target then
          report
            "GFS015"
            ("." + method.Name)
            $"Override target '{target}' conflicts with a generated class or property name."

        if isValid () then
          overrides.Add
            { Name = target
              ImplementationName = method.Name
              ReturnType = TypeReference.ofType method.ReturnType
              Parameters = ps |> Array.map TypeReference.ofType }

    overrides.ToArray()

  /// Names reserved by Godot's source generators, including members not accessible on the base type.
  let private generatedMethodNames =
    set
      [ "MethodName"
        "PropertyName"
        "SignalName"
        "GetGodotMethodList"
        "GetGodotSignalList"
        "GetGodotPropertyList"
        "GetGodotPropertyDefaultValues"
        "InvokeGodotClassStaticMethod"
        "get_Impl"
        "set_Impl" ]

  /// Validates explicitly published methods separately from overrides: Godot dispatches by name,
  /// so overloads and inherited-name hiding are rejected rather than exposing an ambiguous API.
  let private analyzeMethods
    (typ: Type)
    (baseType: Type)
    (memberNames: HashSet<string>)
    (exports: ExportDefinition array)
    (overrides: OverrideDefinition array)
    report
    checkName
    isValid
    =
    let published = ResizeArray<ForwardedMethodDefinition>()
    let names = HashSet<string>(overrides |> Array.map _.Name, StringComparer.Ordinal)

    // C# reserves these accessor method names even though the Export properties are private.
    for prop in exports do
      names.Add("get_" + prop.Name) |> ignore
      names.Add("set_" + prop.Name) |> ignore

    for method in
      methods typ
      |> Array.sortBy (fun method -> method.ToString()) do
      match attribute "GodotWithFSharp.GenerateGodotMethod" method with
      | None -> ()
      | Some attr ->
        let target =
          if
            attr.ConstructorArguments.Count = 0
            || isNull (argument 0 attr)
          then
            method.Name
          else
            argument 0 attr :?> string

        let suffix = "." + method.Name
        checkName suffix target
        checkName suffix method.Name
        let parameters = method.GetParameters()
        let parameterTypes = parameters |> Array.map _.ParameterType

        if
          attribute "GodotWithFSharp.GenerateGodotOverride" method
          |> Option.isSome
        then
          report "GFS024" suffix "Choose GenerateGodotMethod or GenerateGodotOverride, not both."

        if
          not method.IsPublic
          || method.IsStatic
          || method.IsGenericMethod
          || method.IsSpecialName
          || parameters
             |> Array.exists (fun parameter -> parameter.IsOptional || parameter.IsOut)
          || Array.append parameterTypes [| method.ReturnType |]
             |> Array.exists (fun typ ->
               typ.IsByRef
               || typ.IsPointer
               || typ.ContainsGenericParameters
             )
        then
          report
            "GFS021"
            suffix
            "Published methods must be public ordinary instance methods without generic, optional, ref/out, or pointer signatures."

        let supportedType (typ: Type) = typ.IsVisible && variantCompatible typ

        if
          not (
            parameterTypes
            |> Array.forall supportedType
          )
          || (method.ReturnType.FullName
              <> "System.Void"
              && not (supportedType method.ReturnType))
        then
          report
            "GFS022"
            suffix
            "Published parameters and return values must be public Godot Variant-compatible types (or void for the return)."

        let hidesBase =
          not (isNull baseType)
          && baseType.GetMember(target, memberFlags)
             |> Array.exists accessibleMember

        if
          not (names.Add target)
          || memberNames.Contains target
          || generatedMethodNames.Contains target
          || hidesBase
        then
          report
            "GFS023"
            suffix
            $"Published name '{target}' conflicts with a generated or inherited member; choose a unique name."

        if isValid () then
          published.Add
            { Name = target
              ImplementationName = method.Name
              ReturnType = TypeReference.ofType method.ReturnType
              Parameters =
                parameterTypes
                |> Array.map TypeReference.ofType }

    published.ToArray()

  /// Ensures the generated concrete class implements every abstract base callback it inherits.
  /// Automatic disposal can supply the non-generic notification callback without an explicit override.
  let private validateAbstractMembers (baseType: Type) autoDispose (overrides: OverrideDefinition array) report =
    if not (isNull baseType) then
      for required in
        baseType.GetMethods(
          BindingFlags.Instance
          ||| BindingFlags.Public
          ||| BindingFlags.NonPublic
        )
        |> Array.filter _.IsAbstract do
        if
          not (
            autoDispose
            && notificationSignature required
            || overrides
               |> Seq.exists (fun m ->
                 m.Name = required.Name
                 && m.Parameters = (required.GetParameters()
                                    |> Array.map (fun p -> TypeReference.ofType p.ParameterType))
               )
          )
        then
          report "GFS016" "" $"Abstract base member must be implemented: {required.Name}."

  /// Validates a whole batch and returns nonfatal Export hiding warnings alongside portable definitions.
  /// Invalid batches raise GenerationException and cannot produce output.
  let analyzeTypesWithWarnings (types: seq<Type>) : AnalysisResult =
    let diagnostics = ResizeArray<GenerationDiagnostic>()
    let warnings = ResizeArray<GenerationDiagnostic>()
    let nodes = ResizeArray<NodeDefinition>()
    let names = HashSet<string> StringComparer.OrdinalIgnoreCase

    for typ in types do
      match attribute attributeName typ with
      | None -> ()
      | Some attr ->
        let count = diagnostics.Count

        let flag name fallback =
          attr.NamedArguments
          |> Seq.tryFind (fun value -> value.MemberName = name)
          |> Option.map (fun value -> value.TypedValue.Value :?> bool)
          |> Option.defaultValue fallback

        let disposeImplementation = flag "DisposeImplementation" true

        let implementsDisposable =
          typ.GetInterfaces()
          |> Array.exists (fun contract -> contract.FullName = "System.IDisposable")

        let autoDispose =
          disposeImplementation
          && implementsDisposable

        let report code target message =
          diagnostics.Add
            { Code = code
              Target = typ.FullName + target
              Message = message }

        let warn code target message =
          warnings.Add
            { Code = code
              Target = typ.FullName + target
              Message = message }

        let checkName target name =
          try
            CSharpSyntax.identifier name |> ignore
          with :? ArgumentException as error ->
            report "GFS001" target error.Message

        let name = argument 0 attr :?> string
        let baseType = argument 1 attr :?> Type
        checkName "" name

        if name = "Impl" then
          report "GFS002" "" "The generated class name 'Impl' conflicts with the runtime property."

        if not (names.Add name) then
          report "GFS003" "" $"Duplicate generated filename: {name}.cs."

        validateImplementation typ baseType report
        let memberNames = HashSet<string> StringComparer.Ordinal
        memberNames.Add "Impl" |> ignore

        memberNames.Add "_godotImplementationDisposed"
        |> ignore

        memberNames.Add name |> ignore


        let isValid () = diagnostics.Count = count
        let exports = analyzeExports typ baseType memberNames report warn checkName isValid
        validateAutomaticMembers name baseType autoDispose memberNames report
        let overrides = analyzeOverrides typ baseType memberNames report checkName isValid

        let published =
          analyzeMethods typ baseType memberNames exports overrides report checkName isValid

        validateAbstractMembers baseType autoDispose overrides report

        if diagnostics.Count = count then
          nodes.Add
            { Name = name
              Implementation = TypeReference.ofType typ
              BaseType = TypeReference.ofType baseType
              Exports = exports
              Overrides = overrides
              Methods = published
              Tool = flag "Tool" false
              DisposeImplementation = disposeImplementation
              ImplementsDisposable = implementsDisposable }

    if diagnostics.Count > 0 then
      raise (GenerationException(diagnostics.ToArray()))

    { Nodes = nodes.ToArray()
      Warnings = warnings.ToArray() }

  /// Returns validated definitions only. Use analyzeTypesWithWarnings to inspect nonfatal diagnostics.
  let analyzeTypes (types: seq<Type>) = (analyzeTypesWithWarnings types).Nodes
