/// Exercises the MSBuild process adapter with a controlled CLI, separately from generator semantics.
module GodotWithFSharp.Test.BuildTaskTests

open System
open System.IO
open System.Diagnostics
open System.Security
open Microsoft.CodeAnalysis
open NUnit.Framework

let private repository =
  Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))

/// A UTF-8 CLI fixture with success, failure, and sleeping-descendant modes; avoids relying on a
/// particular generator error or a large input to trigger process-adapter behavior.
let private fakeTool =
  """
using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
public static class Program {
  public static int Main(string[] args) {
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    var mode = args[Array.IndexOf(args, "--namespace") + 1];
    var output = args[Array.IndexOf(args, "--output") + 1];
    if (mode == "Child") {
      File.WriteAllText(output, Environment.ProcessId.ToString());
      Thread.Sleep(Timeout.Infinite);
    }
    if (mode == "Timeout") {
      var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, CreateNoWindow = true };
      foreach (var arg in new[] { Assembly.GetExecutingAssembly().Location, "--namespace", "Child", "--output", output })
        start.ArgumentList.Add(arg);
      Process.Start(start);
      Thread.Sleep(Timeout.Infinite);
    }
    Console.WriteLine("output=" + output);
    Console.Error.Write("warning GFS018: Fixture.Value: hidden member\r\n");
    Console.Error.WriteLine("additional diagnostic");
    return mode == "Error" ? 7 : 0;
  }
}
"""

/// Compiles the dummy CLI and invokes the real task from a temporary MSBuild project.
/// Paths contain spaces and non-ASCII text to expose broken argument quoting or stream decoding.
let private withTask mode action =
  TestSupport.withDirectory (fun directory ->
    let tool = Path.Combine(directory, "Fake Tool.dll")

    File.WriteAllBytes(
      tool,
      TestSupport.compile "FakeTool" OutputKind.ConsoleApplication (TestSupport.platformReferences ()) [ fakeTool ]
    )

    File.WriteAllText(
      Path.ChangeExtension(tool, ".runtimeconfig.json"),
      """{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}"""
    )

    let configuration = DirectoryInfo(AppContext.BaseDirectory).Parent.Name

    let task =
      Path.Combine(
        repository,
        "src/tools/GodotWithFSharp.Build/bin",
        configuration,
        "net8.0/GodotWithFSharp.Build.dll"
      )

    let outputPath = Path.Combine(directory, "output 日本語 with spaces.txt")

    let host =
      if mode = "StartFailure" then
        Path.Combine(directory, "missing-dotnet-host")
      else
        "dotnet"

    let xml = SecurityElement.Escape
    let project = Path.Combine(directory, "Task.proj")

    File.WriteAllText(
      project,
      $"""<Project>
      <UsingTask TaskName="GodotWithFSharp.Build.Generate" AssemblyFile="{xml task}"/>
      <Target Name="Run">
        <GodotWithFSharp.Build.Generate ToolAssembly="{xml tool}" Assemblies="input.dll" Namespace="{mode}"
          OutputDirectory="{xml outputPath}" Owner="owner with spaces" DotNetHost="{xml host}"/>
      </Target>
      </Project>"""
    )

    action directory project outputPath
  )

/// Warnings must remain native build warnings on both successful and failed CLI exits. Startup failures
/// need GFS203, and non-warning stderr must remain visible instead of being swallowed by warning parsing.
[<TestCase("Success", true)>]
[<TestCase("Error", false)>]
[<TestCase("StartFailure", false)>]
let ``task preserves arguments warnings and failure status`` (mode: string) (succeeds: bool) =
  withTask
    mode
    (fun _ project outputPath ->
      let code, output =
        Processes.run 30000 repository "dotnet" [ "msbuild"; project; "-nologo"; "-t:Run"; "-v:normal" ]

      Assert.That((code = 0), Is.EqualTo succeeds, output)

      if mode = "StartFailure" then
        Assert.That(output, Does.Contain "GFS203")
      else
        Assert.That(output, Does.Contain("warning GFS018").And.Contain "Fixture.Value")
        Assert.That(output, Does.Contain("additional diagnostic").And.Contain outputPath)

        if not succeeds then
          Assert.That(output, Does.Contain "GFS203")
    )

/// Wait for the real 120-second task deadline, then verify GFS202 and termination of a known descendant.
/// Checking only the parent exit would miss orphaned processes that retain output handles or keep running.
[<Test>]
let ``generation timeout stops the entire subprocess tree`` () =
  withTask
    "Timeout"
    (fun _ project pidPath ->
      let mutable child: Process option = None

      try
        let code, output =
          Processes.run 150000 repository "dotnet" [ "msbuild"; project; "-nologo"; "-t:Run" ]

        Assert.That(code, Is.Not.Zero, output)
        Assert.That(output, Does.Contain "GFS202")
        Assert.That(File.Exists pidPath, Is.True, "The child must start before testing timeout cleanup.")
        let pid = Int32.Parse(File.ReadAllText pidPath)

        try
          child <- Some(Process.GetProcessById pid)
        with :? ArgumentException ->
          ()

        match child with
        | Some childProcess ->
          Assert.That(childProcess.WaitForExit 10000, Is.True, "Timed-out generator child is still running.")
        | None -> ()
      finally
        if child.IsNone && File.Exists pidPath then
          try
            child <- Some(Process.GetProcessById(Int32.Parse(File.ReadAllText pidPath)))
          with :? ArgumentException ->
            ()

        match child with
        | Some childProcess ->
          if not childProcess.HasExited then
            childProcess.Kill true

          childProcess.Dispose()
        | None -> ()
    )
