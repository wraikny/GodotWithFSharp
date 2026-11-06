namespace GodotWithFSharp.Test

open System
open System.Diagnostics
open System.Text

module internal Processes =
  let runWithEnvironment (timeout: int) workingDirectory executable (arguments: string seq) environment =
    let start = ProcessStartInfo executable
    start.WorkingDirectory <- workingDirectory
    start.UseShellExecute <- false
    start.CreateNoWindow <- true
    start.RedirectStandardOutput <- true
    start.RedirectStandardError <- true
    start.StandardOutputEncoding <- Encoding.UTF8
    start.StandardErrorEncoding <- Encoding.UTF8

    for argument in arguments do
      start.ArgumentList.Add argument

    for name, value in environment do
      start.Environment[name] <- value

    use processHandle = Process.Start start
    let output = processHandle.StandardOutput.ReadToEndAsync()
    let errors = processHandle.StandardError.ReadToEndAsync()

    if not (processHandle.WaitForExit timeout) then
      processHandle.Kill true
      processHandle.WaitForExit()
      failwith $"Process timed out: {executable}\n{output.Result}\n{errors.Result}"

    processHandle.ExitCode, output.Result + errors.Result

  let run timeout workingDirectory executable arguments =
    runWithEnvironment timeout workingDirectory executable arguments []
