using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Build.Framework;

namespace GodotWithFSharp.Build
{
    /// <summary>Runs the generator CLI outside the MSBuild process and translates its diagnostics into build events.</summary>
    public sealed class Generate : ITask
    {
        public IBuildEngine BuildEngine { get; set; } = null!;
        public ITaskHost HostObject { get; set; } = null!;
        /// <summary>Gets or sets the generator DLL executed by the selected dotnet host.</summary>
        [Required] public string ToolAssembly { get; set; } = "";
        /// <summary>Gets or sets resolved implementation references; their FullPath metadata becomes CLI input.</summary>
        [Required] public ITaskItem[] Assemblies { get; set; } = Array.Empty<ITaskItem>();
        /// <summary>Gets or sets the namespace of the generated Godot nodes.</summary>
        [Required] public string Namespace { get; set; } = "";
        /// <summary>Gets or sets the dedicated directory managed by this generation owner.</summary>
        [Required] public string OutputDirectory { get; set; } = "";
        /// <summary>Gets or sets the stable identity checked against the output manifest.</summary>
        [Required] public string Owner { get; set; } = "";
        /// <summary>Gets or sets the host executable, defaulting to dotnet from PATH when empty.</summary>
        public string DotNetHost { get; set; } = "";
        /// <summary>Gets or sets permission to remove all owned sources when the input generates no nodes.</summary>
        public bool AllowEmpty { get; set; }
        /// <summary>Gets or sets permission to replace the manifest's recorded input assembly set.</summary>
        public bool AllowInputChange { get; set; }
        /// <summary>Gets or sets permission to adopt legacy marked sources without an ownership manifest.</summary>
        public bool AdoptExisting { get; set; }

        private void Error(string code, string message) =>
            BuildEngine.LogErrorEvent(new BuildErrorEventArgs(null, code, null, 0, 0, 0, 0, message, null, "GodotWithFSharp"));

        private void Message(string message) =>
            BuildEngine.LogMessageEvent(new BuildMessageEventArgs(message, null, "GodotWithFSharp", MessageImportance.High));

        /// <summary>Promotes GFS warning lines to native MSBuild warnings and returns all remaining stderr text.</summary>
        private string LogWarnings(string text)
        {
            var remaining = new StringBuilder();
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');
                var warning = Regex.Match(line, @"^warning (GFS[0-9]+): (.*)$", RegexOptions.CultureInvariant);
                if (warning.Success)
                {
                    BuildEngine.LogWarningEvent(new BuildWarningEventArgs(null, warning.Groups[1].Value, null,
                        0, 0, 0, 0, warning.Groups[2].Value, null, "GodotWithFSharp"));
                }
                else
                {
                    remaining.AppendLine(line);
                }
            }
            return remaining.ToString().TrimEnd();
        }

        public bool Execute()
        {
            var start = new ProcessStartInfo(string.IsNullOrEmpty(DotNetHost) ? "dotnet" : DotNetHost)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            start.ArgumentList.Add(ToolAssembly);
            foreach (var assembly in Assemblies)
            {
                start.ArgumentList.Add("--assembly");
                start.ArgumentList.Add(assembly.GetMetadata("FullPath"));
            }
            start.ArgumentList.Add("--namespace");
            start.ArgumentList.Add(Namespace);
            start.ArgumentList.Add("--output");
            start.ArgumentList.Add(OutputDirectory);
            start.ArgumentList.Add("--owner");
            start.ArgumentList.Add(Owner);
            if (AllowEmpty) start.ArgumentList.Add("--allow-empty");
            if (AllowInputChange) start.ArgumentList.Add("--allow-input-change");
            if (AdoptExisting) start.ArgumentList.Add("--adopt-existing");
            try
            {
                using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet.");
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(120000))
                {
                    process.Kill(true);
                    process.WaitForExit();
                    Error("GFS202", "Code generation timed out.");
                    return false;
                }
                Message(output.GetAwaiter().GetResult());
                var error = LogWarnings(errors.GetAwaiter().GetResult());
                if (process.ExitCode != 0)
                {
                    Error("GFS203", "Code generation failed: " + error);
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(error)) Message(error);
                return true;
            }
            catch (Exception error)
            {
                Error("GFS203", "Could not run code generation: " + error.Message);
                return false;
            }
        }
    }
}
