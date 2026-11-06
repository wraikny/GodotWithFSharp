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

let private generated name text : GeneratedFile =
  { Name = name
    Content = Output.marker + "\n" + text + "\n" }

let private originals =
  [| generated "First.cs" "// first"; generated "Deleted.cs" "// deleted" |]

let private snapshot directory =
  Directory.GetFiles directory
  |> Array.filter (fun path ->
    Path.GetFileName path
    <> ".godotwithfsharp.lock"
  )
  |> Array.map (fun path -> Path.GetFileName path, File.ReadAllBytes path)
  |> Map.ofArray

let private journal directory files =
  File.WriteAllText(
    Path.Combine(directory, journalName),
    JsonSerializer.Serialize({ Version = 1; Files = files }: OutputJournal)
  )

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
