using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// C# script authoring and compilation commands.
    /// </summary>
    public static class ScriptHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("script.list", List);
            bridge.Register("script.create", Create);
            bridge.Register("script.read", Read);
            bridge.Register("script.update", Update);
            bridge.Register("script.delete", Delete);
            bridge.Register("script.compile", Compile);
            bridge.Register("script.compile_status", CompileStatus);
        }

        private static object List(JObject args)
        {
            var types = new JArray();
            foreach (var t in TypeCache.ScriptTypes)
            {
                types.Add(new JObject
                {
                    ["name"] = t.Name,
                    ["fullName"] = t.FullName,
                    ["assembly"] = t.Assembly.GetName().Name,
                });
            }
            var files = new JArray();
            if (JsonHelper.Bool(args, "includeFiles", true))
            {
                var sourceFolder = Editor.Instance.ContentDatabase.Game.Source.Folder;
                void Walk(FlaxEditor.Content.ContentFolder f)
                {
                    foreach (var child in f.Children)
                    {
                        if (child is FlaxEditor.Content.ScriptItem si)
                            files.Add(new JObject { ["path"] = si.Path, ["scriptName"] = si.ScriptName, ["isValid"] = si.IsValid });
                        else if (child is FlaxEditor.Content.ContentFolder sub)
                            Walk(sub);
                    }
                }
                Walk(sourceFolder);
            }
            return new JObject { ["types"] = types, ["files"] = files };
        }

        private static string ResolveScriptPath(JObject args)
        {
            var path = JsonHelper.Str(args, "path");
            if (!string.IsNullOrEmpty(path))
                return JsonHelper.NormalizePath(path);
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name))
                throw new McpException("Missing 'name' or 'path'.");
            var item = Editor.Instance.ContentDatabase.FindScriptWitScriptName(name);
            if (item == null)
                throw new McpException($"Script '{name}' not found in the content database.");
            return item.Path;
        }

        private static object Create(JObject args)
        {
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name) || !Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new McpException("Invalid script name (must be a valid C# identifier).");
            var folder = JsonHelper.Str(args, "folder");
            string moduleDir;
            if (!string.IsNullOrEmpty(folder))
            {
                moduleDir = StringUtils.CombinePaths(Globals.ProjectSourceFolder, folder);
            }
            else
            {
                var dirs = Directory.GetDirectories(Globals.ProjectSourceFolder);
                moduleDir = dirs.FirstOrDefault(d => Directory.GetFiles(d, "*.Build.cs").Length > 0) ?? Globals.ProjectSourceFolder;
            }
            if (!Directory.Exists(moduleDir))
                throw new McpException($"Source folder not found: {moduleDir}");
            var path = StringUtils.CombinePaths(moduleDir, name + ".cs");
            if (File.Exists(path) && !JsonHelper.Bool(args, "overwrite"))
                throw new McpException($"Script already exists: {path} (use overwrite=true to replace).");
            var template = JsonHelper.Str(args, "template", "empty");
            File.WriteAllText(path, BuildTemplate(name, template));
            ScriptsBuilder.MarkWorkspaceDirty();
            bool compile = JsonHelper.Bool(args, "compile", true);
            if (compile && !ScriptsBuilder.IsCompiling)
                ScriptsBuilder.Compile();
            return new { path, name, compileStarted = compile };
        }

        private static string BuildTemplate(string name, string template)
        {
            switch (template.ToLowerInvariant())
            {
                case "rotator":
                    return $@"using FlaxEngine;

public class {name} : Script
{{
    [Tooltip(""Rotation speed in degrees per second around Y axis."")]
    public float Speed = 90.0f;

    public override void OnUpdate()
    {{
        Actor.LocalEulerAngles += new Float3(0, Speed * Time.DeltaTime, 0);
    }}
}}
";
                case "mover":
                    return $@"using FlaxEngine;

public class {name} : Script
{{
    [Tooltip(""Movement direction (world space)."")]
    public Vector3 Direction = Vector3.Up;

    [Tooltip(""Movement speed in units per second."")]
    public float Speed = 100.0f;

    public override void OnUpdate()
    {{
        Actor.Position += Direction * Speed * Time.DeltaTime;
    }}
}}
";
                default:
                    return $@"using FlaxEngine;

public class {name} : Script
{{
    public override void OnStart()
    {{
    }}

    public override void OnUpdate()
    {{
    }}
}}
";
            }
        }

        private static object Read(JObject args)
        {
            var path = ResolveScriptPath(args);
            if (!File.Exists(path))
                throw new McpException($"Script file not found: {path}");
            return new { path, content = File.ReadAllText(path) };
        }

        private static object Update(JObject args)
        {
            var path = ResolveScriptPath(args);
            var content = JsonHelper.Str(args, "content");
            if (content == null)
                throw new McpException("Missing 'content'.");
            File.WriteAllText(path, content);
            ScriptsBuilder.MarkWorkspaceDirty();
            bool compile = JsonHelper.Bool(args, "compile", true);
            if (compile && !ScriptsBuilder.IsCompiling)
                ScriptsBuilder.Compile();
            return new { path, updated = true, compileStarted = compile };
        }

        private static object Delete(JObject args)
        {
            var path = ResolveScriptPath(args);
            Content.DeleteScript(path);
            ScriptsBuilder.MarkWorkspaceDirty();
            return new { deleted = path };
        }

        private static object Compile(JObject args)
        {
            if (ScriptsBuilder.IsCompiling)
                return new { started = false, alreadyCompiling = true };
            ScriptsBuilder.Compile();
            return new { started = true };
        }

        private static object CompileStatus(JObject args)
        {
            return new
            {
                isCompiling = ScriptsBuilder.IsCompiling,
                lastCompilationFailed = ScriptsBuilder.LastCompilationFailed,
                compilationsCount = ScriptsBuilder.CompilationsCount,
                lastResultSuccess = FlaxMCPEditorPlugin.LastCompilationSuccess,
                isSourceDirty = ScriptsBuilder.IsSourceDirty,
            };
        }
    }
}