# Godot's editor requires a literal SDK version and rewrites expressions in Project.Sdk.
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('4.6.2', '4.7.2')]
    [string]$Version,
    [ValidateSet('4.6.2', '4.7.2')]
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$projects = @('example/apps/Godot/Example.csproj', 'test/GodotWithFSharp.Integration/Godot/Integration.csproj')
foreach ($project in $projects) {
    $path = Join-Path $repository $project
    $source = [IO.File]::ReadAllText($path)
    $header = [regex]::Match($source, '^<Project Sdk="Godot\.NET\.Sdk/(4\.6\.2|4\.7\.2)">')
    if (-not $header.Success) { throw "Unexpected SDK declaration in $project." }
    if ($ExpectedVersion -and $header.Groups[1].Value -ne $ExpectedVersion) {
        throw "Expected Godot SDK $ExpectedVersion in $project, got $($header.Groups[1].Value)."
    }
    $selected = '<Project Sdk="Godot.NET.Sdk/' + $Version + '">'
    [IO.File]::WriteAllText($path, $selected + $source.Substring($header.Length), [Text.UTF8Encoding]::new($false))
}
