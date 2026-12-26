using System.Linq;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Project-level commands.
    /// </summary>
    public static class ProjectHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("project.info", Info);
            bridge.Register("project.save_all", SaveAll);
        }

        private static object Info(JObject args)
        {
            var editor = Editor.Instance;
            var project = editor.GameProject;
            return new JObject
            {
                ["name"] = project?.Name,
                ["version"] = project?.Version?.ToString(),
                ["company"] = project?.Company,
                ["projectPath"] = project?.ProjectPath,
                ["projectFolder"] = project?.ProjectFolderPath ?? Globals.ProjectFolder,
                ["contentFolder"] = Globals.ProjectContentFolder,
                ["sourceFolder"] = Globals.ProjectSourceFolder,
                ["cacheFolder"] = Globals.ProjectCacheFolder,
                ["engineVersion"] = Globals.EngineVersion,
                ["engineBuild"] = Globals.EngineBuildNumber,
                ["defaultScene"] = project?.DefaultScene,
                ["gameTarget"] = project?.GameTarget,
                ["editorTarget"] = project?.EditorTarget,
                ["references"] = project?.References != null ? new JArray(project.References.Select(r => r.Name)) : null,
                ["isPlayMode"] = Editor.IsPlayMode,
                ["scenesCount"] = Level.ScenesCount,
            };
        }

        private static object SaveAll(JObject args)
        {
            Editor.Instance.SaveAll();
            return new { saved = true };
        }
    }
}