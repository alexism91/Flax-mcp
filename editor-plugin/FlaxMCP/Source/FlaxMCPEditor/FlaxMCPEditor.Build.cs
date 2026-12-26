using System.IO;
using Flax.Build;
using Flax.Build.NativeCpp;

public class FlaxMCPEditor : GameEditorModule
{
    /// <inheritdoc />
    public override void Setup(BuildOptions options)
    {
        base.Setup(options);

        options.PublicDependencies.Add("FlaxMCP");
        BuildNativeCode = false;
        options.ScriptingAPI.IgnoreMissingDocumentationWarnings = true;

        // The HTTP bridge uses TcpListener/NetworkStream which are not in Flax's default C# references.
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        foreach (var name in new[] { "System.Net.Sockets.dll", "System.Collections.Immutable.dll", "System.Reflection.Metadata.dll", "System.Diagnostics.Process.dll" })
        {
            var path = Path.Combine(runtimeDir, name);
            if (File.Exists(path))
                options.ScriptingAPI.FileReferences.Add(path);
        }

        // Roslyn (shipped with Flax.Build) powers the code.execute command.
        var toolsDir = Path.GetDirectoryName(typeof(GameModule).Assembly.Location);
        foreach (var name in new[] { "Microsoft.CodeAnalysis.dll", "Microsoft.CodeAnalysis.CSharp.dll" })
        {
            var path = Path.Combine(toolsDir, name);
            if (File.Exists(path))
                options.ScriptingAPI.FileReferences.Add(path);
        }
    }
}