using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using FlaxEngine;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Executes arbitrary C# statements inside the editor (compiled with Roslyn against all loaded
    /// engine/game assemblies, invoked on the main thread). This gives full access to every engine API.
    /// </summary>
    public static class CodeHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("code.execute", Execute);
        }

        private static readonly string[] DefaultUsings =
        {
            "System",
            "System.Collections.Generic",
            "System.Linq",
            "System.Reflection",
            "FlaxEngine",
            "FlaxEditor",
            "Newtonsoft.Json.Linq",
        };

        private static object Execute(JObject args)
        {
            var code = JsonHelper.Str(args, "code");
            if (string.IsNullOrEmpty(code))
                throw new McpException("Missing 'code' (C# statements; may return a value).");
            var extraUsings = (args["usings"] as JArray)?.Select(u => u.Value<string>()).Where(u => !string.IsNullOrEmpty(u)).ToArray() ?? Array.Empty<string>();

            return new PendingResult
            {
                Wait = () =>
                {
                    var assembly = Compile(code, extraUsings);
                    var type = assembly.GetType("__McpCode");
                    var method = type?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
                    if (method == null)
                        throw new McpException("Internal error: compiled entry point not found.");

                    var start = DateTime.UtcNow;
                    object result;
                    try
                    {
                        result = McpBridge.RunOnMain(() => method.Invoke(null, null), 60000);
                    }
                    catch (TargetInvocationException ex)
                    {
                        var inner = ex.InnerException ?? ex;
                        throw new McpException($"Code threw {inner.GetType().Name}: {inner.Message}\n{inner.StackTrace}");
                    }

                    var logs = new JArray();
                    foreach (var e in McpLog.Get(200, null))
                    {
                        if (e.Time < start) continue;
                        logs.Add(new JObject { ["level"] = e.Level.ToString(), ["message"] = e.Message });
                    }
                    return new JObject
                    {
                        ["result"] = JsonHelper.ToJson(result),
                        ["logs"] = logs,
                    };
                },
            };
        }

        private static bool IsManagedAssembly(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                using (var pe = new System.Reflection.PortableExecutable.PEReader(fs))
                {
                    return pe.HasMetadata;
                }
            }
            catch
            {
                return false;
            }
        }

        private static Assembly Compile(string code, string[] extraUsings)
        {
            var usings = string.Join("\n", DefaultUsings.Concat(extraUsings).Select(u => $"using {u};"));
            var source = usings + "\n\npublic static class __McpCode\n{\n    public static object Run()\n    {\n" + code + "\n        return null;\n    }\n}\n";

            var references = new List<MetadataReference>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic) continue;
                var location = asm.Location;
                if (string.IsNullOrEmpty(location) || !File.Exists(location)) continue;
                if (seen.Add(Path.GetFileName(location)))
                    references.Add(MetadataReference.CreateFromFile(location));
            }
            foreach (var dll in Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"))
            {
                if (!seen.Add(Path.GetFileName(dll))) continue;
                if (!IsManagedAssembly(dll)) continue;
                references.Add(MetadataReference.CreateFromFile(dll));
            }

            var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
            var compilation = CSharpCompilation.Create(
                "McpCode_" + Guid.NewGuid().ToString("N"),
                new[] { tree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: true));

            using (var ms = new MemoryStream())
            {
                var emit = compilation.Emit(ms);
                if (!emit.Success)
                {
                    var errors = string.Join("\n", emit.Diagnostics
                        .Where(d => d.Severity == DiagnosticSeverity.Error)
                        .Take(20)
                        .Select(d => d.ToString()));
                    throw new McpException("C# compilation failed:\n" + errors);
                }
                return Assembly.Load(ms.ToArray());
            }
        }
    }
}