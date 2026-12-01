/// Executes generated notification bodies to isolate exception and disposal-guard behavior from Godot.
module GodotWithFSharp.Test.LifetimeGenerationTests

open System
open System.Reflection
open NUnit.Framework
open GodotWithFSharp.CodeGenerator

/// Compiles a generated disposable node with a managed Node double and configurable throwing callbacks.
/// This checks generated control flow; engine notification delivery is covered by GodotIntegrationTests.
let private create () =
  let definition =
    { Name = "Probe"
      Implementation = TypeReference.named "Lifetime.Implementation" [||]
      BaseType = TypeReference.named "Godot.Node" [||]
      Exports = [||]
      Methods = [||]
      Overrides =
        [| { Name = "_Notification"
             ImplementationName = "Notify"
             ReturnType = Void
             Parameters = [| TypeReference.named "System.Int32" [||] |] } |]
      Tool = false
      DisposeImplementation = true
      ImplementsDisposable = true }

  let source =
    (Generator.generateDefinitions "Generated" [| definition |]).[0].Content

  let support =
    """
namespace Godot { public class Node {
  public const int NotificationPredelete = 1;
  public virtual void _Notification(int what) { }
} }
namespace GodotWithFSharp { public interface RuntimeObject<N,I> { I Impl { get; } } }
namespace Lifetime {
  public class Implementation : System.IDisposable {
    public Implementation(Godot.Node node) { }
    public bool ThrowNotify, ThrowDispose;
    public int Notifications, Disposals;
    public void Notify(int what) { Notifications++; if (ThrowNotify) throw new System.InvalidOperationException("notification"); }
    public void Dispose() { Disposals++; if (ThrowDispose) throw new System.InvalidOperationException("dispose"); }
  }
}
"""

  let assembly =
    Assembly.Load(TestSupport.library (TestSupport.platformReferences ()) [ support; source ])

  let node = Activator.CreateInstance(assembly.GetType("Generated.Probe", true))
  let impl = node.GetType().GetProperty("Impl").GetValue node
  node, impl

/// Cleanup must run even when user notification handling throws. The disposal guard must be set before
/// Dispose runs, so a throwing Dispose cannot cause a later final notification to dispose the object twice.
[<TestCase(false, false)>]
[<TestCase(true, false)>]
[<TestCase(false, true)>]
[<TestCase(true, true)>]
let ``final notification always disposes once including exception paths`` throwNotify throwDispose =
  let node, impl = create ()
  let typ = impl.GetType()
  typ.GetField("ThrowNotify").SetValue(impl, throwNotify)
  typ.GetField("ThrowDispose").SetValue(impl, throwDispose)

  let invoke () =
    node.GetType().GetMethod("_Notification").Invoke(node, [| box 1 |])
    |> ignore

  if throwNotify || throwDispose then
    let error = Assert.Throws<TargetInvocationException>(fun () -> invoke ())
    Assert.That(error.InnerException.Message, Is.EqualTo(if throwDispose then "dispose" else "notification"))
  else
    invoke ()

  Assert.That(typ.GetField("Disposals").GetValue impl, Is.EqualTo 1)
  typ.GetField("ThrowNotify").SetValue(impl, false)
  invoke ()
  Assert.That(typ.GetField("Disposals").GetValue impl, Is.EqualTo 1)
  Assert.That(typ.GetField("Notifications").GetValue impl, Is.EqualTo 2)

/// An exception in a normal notification must not be mistaken for final deletion and release the implementation.
[<Test>]
let ``ordinary notifications including failures do not dispose`` () =
  let node, impl = create ()
  impl.GetType().GetField("ThrowNotify").SetValue(impl, true)

  Assert.Throws<TargetInvocationException>(fun () ->
    node.GetType().GetMethod("_Notification").Invoke(node, [| box 42 |])
    |> ignore
  )
  |> ignore

  Assert.That(impl.GetType().GetField("Disposals").GetValue impl, Is.Zero)
