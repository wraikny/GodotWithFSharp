/// Tests generation-target preconditions and project-reference policy independently of consumer compilation.
module GodotWithFSharp.Test.BuildTargetTests

open System.IO
open System.Security
open NUnit.Framework

let private repository =
  Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))

/// Builds a minimal MSBuild consumer with controlled reference resolution, avoiding unrelated restore failures.
let private project directory implementation ns =
  let targets =
    SecurityElement.Escape(Path.Combine(repository, "build/GodotWithFSharp.targets"))

  let path = Path.Combine(directory, "Consumer.proj")

  File.WriteAllText(
    path,
    $"""<Project>
    <PropertyGroup><GodotWithFSharpNamespace>{ns}</GodotWithFSharpNamespace></PropertyGroup>
    <Import Project="{targets}"/>
    <Target Name="ResolveProjectReferences">
      <ItemGroup>{implementation}</ItemGroup>
    </Target>
    </Project>"""
  )

  path

/// Missing implementation references and namespaces must produce their specific actionable GFS codes,
/// without creating a generation directory or reaching the CLI task.
[<TestCase(false, "Example", "GFS204")>]
[<TestCase(true, "", "GFS205")>]
let ``generation preconditions report actionable errors without output``
  (hasImplementation: bool)
  (ns: string)
  (expected: string)
  =
  TestSupport.withDirectory (fun directory ->
    let item =
      if hasImplementation then
        """<ProjectReference Include="Input.fsproj" GodotWithFSharpImplementation="true"/>"""
      else
        ""

    let path = project directory item ns

    let code, output =
      Processes.run 30000 repository "dotnet" [ "msbuild"; path; "-nologo"; "-t:GenerateGodotWithFSharp" ]

    Assert.That(code, Is.Not.Zero, output)
    Assert.That(output, Does.Contain expected)
    Assert.That(Directory.Exists(Path.Combine(directory, "scripts/generated")), Is.False)
  )

/// IDE evaluation must not generate files or complain about temporarily incomplete consumer configuration.
[<Test>]
let ``design time builds do not start generation or create output`` () =
  TestSupport.withDirectory (fun directory ->
    let path = project directory "" ""

    let code, output =
      Processes.run
        30000
        repository
        "dotnet"
        [ "msbuild"
          path
          "-nologo"
          "-t:GenerateGodotWithFSharp"
          "-p:DesignTimeBuild=true" ]

    Assert.That(code, Is.Zero, output)
    Assert.That(Directory.Exists(Path.Combine(directory, "scripts/generated")), Is.False)
  )

/// A Godot app's output, target framework, or RID must not redirect the helper tools' own build outputs.
/// Inspect the reference metadata carrying the removal policy without downloading RID-specific packs.
[<Test>]
let ``consumer output and runtime properties are removed from tool references`` () =
  TestSupport.withDirectory (fun directory ->
    let path = project directory "" "Example"

    let code, output =
      Processes.run
        30000
        repository
        "dotnet"
        [ "msbuild"
          path
          "-nologo"
          "-getItem:ProjectReference"
          "-p:RuntimeIdentifier=win-x64"
          "-p:OutputPath=consumer-output"
          "-p:BaseIntermediateOutputPath=consumer-obj" ]

    Assert.That(code, Is.Zero, output)
    use document = System.Text.Json.JsonDocument.Parse output

    let items =
      document.RootElement
        .GetProperty("Items")
        .GetProperty("ProjectReference")
        .EnumerateArray()
      |> Seq.toArray

    Assert.That(items.Length, Is.EqualTo 2)

    for item in items do
      let removed = item.GetProperty("GlobalPropertiesToRemove").GetString().Split ';'

      for name in
        [ "RuntimeIdentifier"
          "OutputPath"
          "BaseIntermediateOutputPath"
          "TargetFramework" ] do
        Assert.That(removed, Does.Contain name)
  )
