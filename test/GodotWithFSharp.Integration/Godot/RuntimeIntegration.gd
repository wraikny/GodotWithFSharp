extends SceneTree

## Numeric equality cannot distinguish zero signs; inspect the IEEE bits of GDScript's double value.
func is_negative_zero(value: float) -> bool:
    var bytes = PackedByteArray()
    bytes.resize(8)
    bytes.encode_double(0, value)
    return value == 0.0 and bytes.decode_s64(0) < 0

## Exercises engine default evaluation, tree reentry, final disposal, and the F# runtime-helper probes.
## Managed compilation alone cannot verify Godot's script/resource lifecycle or editor default extraction.
func _initialize():
    var node_script = load("res://scripts/generated/LifecycleProbe.cs")
    var instance = node_script.new()
    var observer = node_script.new()
    root.add_child(instance)
    await process_frame
    var valid = instance.get("EnterCount") == 1 and instance.get("ReadyCount") == 1
    valid = valid and node_script.get_property_default_value("Offset") == Vector2(12.0, 34.0)
    valid = valid and instance.get("Offset") == Vector2(12.0, 34.0)
    valid = valid and node_script.get_property_default_value("NegativeSpeed") == -12.5
    valid = valid and instance.get("NegativeSpeed") == -12.5
    valid = valid and node_script.get_property_default_value("NegativeMode") == -1
    valid = valid and instance.get("NegativeMode") == -1
    valid = valid and is_negative_zero(node_script.get_property_default_value("NegativeZero"))
    valid = valid and is_negative_zero(instance.get("NegativeZero"))
    # Leaving the tree must preserve the implementation; ordinary reentry does not request another Ready.
    root.remove_child(instance)
    valid = valid and instance.get("ExitCount") == 1 and observer.get("DisposedCount") == 0
    root.add_child(instance)
    valid = valid and instance.get("EnterCount") == 2 and instance.get("ReadyCount") == 1
    # RequestReady explicitly opts into a second Ready without constructing a replacement implementation.
    root.remove_child(instance)
    instance.request_ready()
    root.add_child(instance)
    valid = valid and instance.get("EnterCount") == 3 and instance.get("ReadyCount") == 2
    instance.free()
    valid = valid and observer.get("DisposedCount") == 1 and observer.get("OrderValid")

    # Constructor-owned resources must be released even if the node never entered the tree.
    var never_entered = node_script.new()
    never_entered.free()
    valid = valid and observer.get("DisposedCount") == 2
    # Borrowed IDisposable implementations must remain the caller's responsibility when the node is freed.
    var borrowed = load("res://scripts/generated/BorrowedProbe.cs").new()
    borrowed.free()
    valid = valid and observer.get("DisposedCount") == 2
    # Ready supplies a live tree for path lookups; the F# probe also checks PackedScene success and cleanup.
    var helper = load("res://scripts/generated/HelperProbe.cs").new()
    root.add_child(helper)
    valid = valid and helper.get("Valid")
    helper.free()

    # Public bridges must be registered with Godot, not merely callable through managed reflection.
    var method_node = node_script.new()
    valid = valid and method_node.has_method("TakeDamage") and method_node.has_method("OnPulse")
    valid = valid and not method_node.has_method("AccumulateDamage")
    valid = valid and method_node.call("TakeDamage", 3) == 3
    valid = valid and method_node.call("TakeDamage", 4) == 7
    valid = valid and method_node.call("event", "hello") == "hello"
    # Pack and instantiate a real persistent connection to exercise the scene signal target contract.
    var timer = Timer.new()
    timer.name = "PulseSource"
    method_node.add_child(timer)
    timer.owner = method_node
    timer.timeout.connect(Callable(method_node, "OnPulse"), Object.CONNECT_PERSIST)
    var method_scene = PackedScene.new()
    valid = valid and method_scene.pack(method_node) == OK
    var restored = method_scene.instantiate()
    valid = valid and restored.call("GetDamage") == 0
    restored.get_node("PulseSource").emit_signal("timeout")
    valid = valid and restored.call("GetDamage") == 1
    restored.free()
    method_node.free()
    observer.free()
    if not valid:
        printerr("Runtime integration contract failed: defaults, lifecycle, implementation lookup, or public methods.")
        quit(1)
        return
    print("RUNTIME_INTEGRATION_OK")
    quit(0)
