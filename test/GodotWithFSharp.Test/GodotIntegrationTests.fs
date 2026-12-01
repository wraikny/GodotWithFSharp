/// Runs the real Godot .NET editor and runtime to verify behavior that managed compilation cannot prove.
module GodotWithFSharp.Test.GodotIntegrationTests

open System
open System.IO
open NUnit.Framework
open GodotWithFSharp.Test

let private repository =
  Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))

/// Godot computes editor defaults and loads serialized scene overrides outside the generator. Build and
/// import real projects, then require explicit success markers for defaults, example behavior, lifecycle,
/// and runtime helpers; engine ERROR lines are failures even when the process returns zero.
[<Test; Category("Godot")>]
let ``Godot editor defaults scene values lifecycle and runtime helpers work together`` () =
  let engine = Environment.GetEnvironmentVariable "GODOT_BIN"

  if String.IsNullOrWhiteSpace engine then
    Assert.Ignore "Set GODOT_BIN to a matching Godot .NET executable to run engine integration tests."

  Assert.That(File.Exists engine, Is.True, "GODOT_BIN must point to an executable.")
  let code, version = Processes.run 30000 repository engine [ "--version" ]
  Assert.That(code, Is.Zero, version)
  Assert.That(version.Trim(), Does.StartWith $"{TestSupport.godotVersion}.stable.mono", version)

  let logs =
    Path.Combine(
      Path.GetTempPath(),
      "GodotWithFSharp Engine "
      + Guid.NewGuid().ToString "N"
    )

  Directory.CreateDirectory logs |> ignore

  try
    // Each engine step needs both a clean log and its success marker; exit status alone can miss script errors.
    let run app name extra marker =
      let code, output =
        Processes.run
          120000
          repository
          engine
          ([ "--headless"; "--path"; app; "--log-file"; Path.Combine(logs, name + ".log") ]
           @ extra)

      Assert.That(code, Is.Zero, output)
      Assert.That(output, Does.Not.Contain "ERROR:", output)

      if not (String.IsNullOrEmpty marker) then
        Assert.That(output, Does.Contain marker, output)

      TestContext.Progress.WriteLine output

    // Build through the consumer SDK before importing resources so Godot loads the current generated scripts.
    let build path =
      let code, output =
        Processes.run 180000 repository "dotnet" [ "build"; path; "--nologo"; "--verbosity"; "minimal"; "-m:1" ]

      Assert.That(code, Is.Zero, output)

    let example = Path.Combine(repository, "example/apps/Godot")
    build (Path.Combine(example, "Example.csproj"))
    run example "example-import" [ "--editor"; "--import" ] ""

    run
      example
      "export-defaults"
      [ "--script"
        Path.Combine(__SOURCE_DIRECTORY__, "Godot/ExportDefaults.gd")
        "--quit-after"
        "120" ]
      "EXPORT_DEFAULTS_OK"

    run example "example-smoke" [ "--quit-after"; "120"; "--"; "--smoke-test" ] "EXAMPLE_SMOKE_TEST_OK"
    let integration = Path.Combine(repository, "test/GodotWithFSharp.Integration/Godot")
    build (Path.Combine(integration, "Integration.csproj"))
    run integration "integration-import" [ "--editor"; "--import" ] ""

    run
      integration
      "runtime-integration"
      [ "--script"; "res://RuntimeIntegration.gd"; "--quit-after"; "120" ]
      "RUNTIME_INTEGRATION_OK"
  finally
    Directory.Delete(logs, true)
