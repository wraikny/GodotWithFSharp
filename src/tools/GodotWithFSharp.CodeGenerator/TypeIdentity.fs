namespace GodotWithFSharp.CodeGenerator

open System

/// Compares types across execution and metadata-only reflection contexts.
module internal TypeIdentity =
  /// Compares a closed type's CLR name and simple assembly name, without requiring reference identity.
  /// Metadata resolution rejects conflicting assembly versions before analysis uses this comparison.
  let same (a: Type) (b: Type) =
    a.FullName = b.FullName
    && a.Assembly.GetName().Name = b.Assembly.GetName().Name
