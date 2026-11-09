/// Protects ownership and interrupted-update recovery, asserting existing files survive rejected operations.
module GodotWithFSharp.Test.OutputRecoveryTests

open System
open System.IO
open System.Text
open System.Text.Json
open System.Security.Cryptography
open NUnit.Framework
open GodotWithFSharp.CodeGenerator

let private journalName = ".godotwithfsharp.transaction.json"

let private hash content =
  Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content: string)))

/// Creates minimal marker-bearing sources; these tests exercise output ownership, not C# syntax.
let private generated name text : GeneratedFile =
  { Name = name
    Content = Output.marker + "\n" + text + "\n" }

let private originals =
  [| generated "First.cs" "// first"; generated "Deleted.cs" "// deleted" |]

/// Captures exact file bytes while excluding the coordination lock, which may be created by valid writes.
let private snapshot directory =
  Directory.GetFiles directory
  |> Array.filter (fun path ->
    Path.GetFileName path
    <> ".godotwithfsharp.lock"
  )
  |> Array.map (fun path -> Path.GetFileName path, File.ReadAllBytes path)
  |> Map.ofArray

/// Materializes the persisted recovery format to simulate interruption at precise per-file states.
let private journal directory files =
  File.WriteAllText(
    Path.Combine(directory, journalName),
    JsonSerializer.Serialize({ Version = 1; Files = files }: OutputJournal)
  )

/// An interrupted batch can span updates, deletions, creations, and the manifest. Restore all before-images
/// and verify idempotence; a dry run must leave the interrupted state untouched. Individual replacements
/// are atomic, while the journal supplies recovery across the batch.
[<Test>]
let ``recovery restores mixed updates deletions creations and manifest atomically`` () =
  TestSupport.withDirectory (fun directory ->
    Output.write Output.defaults directory originals
    |> ignore

    let before = snapshot directory
    let updated = generated "First.cs" "// partial update"
    let created = generated "Created.cs" "// partial creation"
    let manifestBefore = File.ReadAllText(Path.Combine(directory, Output.manifestName))
    let manifestAfter = manifestBefore.Replace("Deleted.cs", "Created.cs")
    File.WriteAllText(Path.Combine(directory, updated.Name), updated.Content)
    File.Delete(Path.Combine(directory, "Deleted.cs"))
    File.WriteAllText(Path.Combine(directory, created.Name), created.Content)
    File.WriteAllText(Path.Combine(directory, Output.manifestName), manifestAfter)

    journal
      directory
      [| { Name = updated.Name
           Before = originals[0].Content
           Existed = true
           AfterHash = hash updated.Content }
         { Name = "Deleted.cs"
           Before = originals[1].Content
           Existed = true
           AfterHash = "" }
         { Name = created.Name
           Before = ""
           Existed = false
           AfterHash = hash created.Content }
         { Name = Output.manifestName
           Before = manifestBefore
           Existed = true
           AfterHash = hash manifestAfter } |]

    let interrupted = snapshot directory

    Assert.Throws<InvalidOperationException>(fun () ->
      Output.plan Output.defaults directory originals
      |> ignore
    )
    |> ignore

    Assert.That(snapshot directory, Is.EqualTo(interrupted :> obj))
    let result = Output.write Output.defaults directory originals
    Assert.That(result.Write, Is.Empty)
    Assert.That(result.Delete, Is.Empty)
    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
    let repeated = Output.write Output.defaults directory originals
    Assert.That(repeated.Write, Is.Empty)
    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
  )

/// A safe first snapshot must not be restored before a later snapshot reveals a manual edit.
/// Reject the whole recovery attempt without touching either file or discarding the journal.
[<Test>]
let ``recovery validates every entry before restoring any file`` () =
  TestSupport.withDirectory (fun directory ->
    Output.write Output.defaults directory originals
    |> ignore

    let partial = originals[0].Content + "// partial"
    File.WriteAllText(Path.Combine(directory, "First.cs"), partial)
    File.AppendAllText(Path.Combine(directory, "Deleted.cs"), "// manual change")

    journal
      directory
      [| { Name = "First.cs"
           Before = originals[0].Content
           Existed = true
           AfterHash = hash partial }
         { Name = "Deleted.cs"
           Before = originals[1].Content
           Existed = true
           AfterHash = "" } |]

    let before = snapshot directory

    Assert.Throws<InvalidOperationException>(fun () ->
      Output.write Output.defaults directory originals
      |> ignore
    )
    |> ignore

    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
  )

/// Malformed ownership records must fail their specific validation rule, not merely throw later for an
/// unrelated collision. Byte snapshots ensure rejection does not alter existing generated sources.
[<TestCase("null", "Invalid output manifest")>]
[<TestCase("{\"Version\":2,\"Owner\":\"GodotWithFSharp\",\"Inputs\":[],\"Files\":[]}", "Invalid output manifest")>]
[<TestCase("{\"Version\":1,\"Owner\":\"GodotWithFSharp\",\"Inputs\":[],\"Files\":[{\"Name\":\"../Outside.cs\",\"Hash\":\"a\"}]}",
           "Invalid manifest entry")>]
[<TestCase("{\"Version\":1,\"Owner\":\"GodotWithFSharp\",\"Inputs\":[],\"Files\":[{\"Name\":\"First.cs\",\"Hash\":\"a\"},{\"Name\":\"first.cs\",\"Hash\":\"a\"}]}",
           "Invalid manifest entry")>]
let ``invalid manifests do not modify output`` (content: string) (expected: string) =
  TestSupport.withDirectory (fun directory ->
    Output.write Output.defaults directory originals
    |> ignore

    File.WriteAllText(Path.Combine(directory, Output.manifestName), content)
    let before = snapshot directory

    let error =
      Assert.Throws<InvalidOperationException>(fun () ->
        Output.write Output.defaults directory originals
        |> ignore
      )

    Assert.That(error.Message, Does.StartWith expected)
    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
  )

/// A journal is not permission to overwrite handwritten or out-of-directory files. Keep a sibling sentinel
/// inside the temporary workspace and verify both the rejection reason and preservation of its bytes.
[<TestCase("../Outside.cs", true)>]
[<TestCase("First.cs", false)>]
let ``invalid recovery paths and unowned snapshots are refused`` name validMarker =
  TestSupport.withDirectory (fun root ->
    let directory = Path.Combine(root, "owned")

    Directory.CreateDirectory directory
    |> ignore

    let sibling = Path.Combine(root, "Outside.cs")
    File.WriteAllText(sibling, "// handwritten sibling")

    Output.write Output.defaults directory originals
    |> ignore

    journal
      directory
      [| { Name = name
           Before =
             if validMarker then
               originals[0].Content
             else
               "// handwritten"
           Existed = true
           AfterHash = "" } |]

    let before = snapshot directory

    let error =
      Assert.Throws<InvalidOperationException>(fun () ->
        Output.write Output.defaults directory originals
        |> ignore
      )

    Assert.That(
      error.Message,
      Does.StartWith(
        if validMarker then
          "Invalid recovery path"
        else
          "Recovery snapshot"
      )
    )

    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
    Assert.That(File.ReadAllText sibling, Is.EqualTo "// handwritten sibling")
  )

/// Changing filename casing can break Godot resource identity differently across filesystems. Require an
/// explicit migration rather than treating a case-only rename as a normal update.
[<Test>]
let ``case only renames require explicit migration`` () =
  TestSupport.withDirectory (fun directory ->
    Output.write Output.defaults directory originals
    |> ignore

    let before = snapshot directory
    let renamed = { originals[0] with Name = "first.cs" }

    let error =
      Assert.Throws<InvalidOperationException>(fun () ->
        Output.write Output.defaults directory [| renamed |]
        |> ignore
      )

    Assert.That(error.Message, Does.Contain "Case-only")
    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
  )

/// A second writer must fail while the directory lock is held, without changing sources or the manifest.
[<Test>]
let ``a competing writer cannot change a locked output directory`` () =
  TestSupport.withDirectory (fun directory ->
    Output.write Output.defaults directory originals
    |> ignore

    let before = snapshot directory

    use heldLock =
      new FileStream(Path.Combine(directory, ".godotwithfsharp.lock"), FileMode.Open, FileAccess.Write, FileShare.None)

    Assert.Throws<IOException>(fun () ->
      Output.write Output.defaults directory [| generated "First.cs" "// replacement" |]
      |> ignore
    )
    |> ignore

    Assert.That(snapshot directory, Is.EqualTo(before :> obj))
  )
