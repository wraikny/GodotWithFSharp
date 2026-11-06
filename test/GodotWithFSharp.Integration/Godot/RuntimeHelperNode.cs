using Godot;

using GodotWithFSharp;

using Integration.Implementation;

// A real Godot script is required so PackedScene preserves the runtime contract.
// The Node2D contract is deliberately mismatched to test actual node-type checks.
public partial class RuntimeHelperNode : Node,
    RuntimeObject<Node, RuntimeHelperImplementation>,
    RuntimeObject<Node2D, RuntimeHelperImplementation>
{
    public RuntimeHelperNode() => RuntimeHelperState.Record(this);

    public RuntimeHelperImplementation Impl => RuntimeHelperState.Read();
}
