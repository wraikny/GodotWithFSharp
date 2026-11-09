using Godot;

using GodotWithFSharp;

using Integration.Implementation;

/// <summary>A real Godot script whose runtime contract survives PackedScene serialization and instantiation.</summary>
/// <remarks>The deliberately mismatched Node2D contract verifies that helpers also check the actual node type.</remarks>
public partial class RuntimeHelperNode : Node,
    RuntimeObject<Node, RuntimeHelperImplementation>,
    RuntimeObject<Node2D, RuntimeHelperImplementation>
{
    /// <summary>Records each newly created root so failure-path tests can verify native-object release.</summary>
    public RuntimeHelperNode() => RuntimeHelperState.Record(this);

    /// <summary>Delegates to a shared fixture selecting a stable value, null, or a counted getter exception.</summary>
    public RuntimeHelperImplementation Impl => RuntimeHelperState.Read();
}
