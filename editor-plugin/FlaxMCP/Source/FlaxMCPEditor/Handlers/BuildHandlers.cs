using System;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Game cooking/build commands.
    /// </summary>
    public static class BuildHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("build.game", BuildGame);
            bridge.Register("build.status", BuildStatus);
            bridge.Register("build.cancel", BuildCancel);
        }

        private static object BuildGame(JObject args)
        {
            if (GameCooker.IsRunning)
                throw new McpException("A game build is already running. Use build.status / build.cancel.");
            var platform = (BuildPlatform)Enum.Parse(typeof(BuildPlatform), JsonHelper.Str(args, "platform", "Windows64"), true);
            var configuration = (BuildConfiguration)Enum.Parse(typeof(BuildConfiguration), JsonHelper.Str(args, "configuration", "Development"), true);
            var outputPath = JsonHelper.Str(args, "outputPath");
            if (string.IsNullOrEmpty(outputPath))
                outputPath = StringUtils.CombinePaths(Globals.ProjectFolder, "Output", platform.ToString());
            outputPath = JsonHelper.NormalizePath(outputPath);
            var preset = JsonHelper.Str(args, "preset");
            var presetTarget = JsonHelper.Str(args, "presetTarget");
            bool started = GameCooker.Build(platform, configuration, outputPath, BuildOptions.None, null, preset, presetTarget);
            return new
            {
                started,
                platform = platform.ToString(),
                configuration = configuration.ToString(),
                outputPath,
            };
        }

        private static object BuildStatus(JObject args)
        {
            return new
            {
                isRunning = GameCooker.IsRunning,
                isCancelRequested = GameCooker.IsCancelRequested,
            };
        }

        private static object BuildCancel(JObject args)
        {
            GameCooker.Cancel(JsonHelper.Bool(args, "waitForEnd"));
            return new { cancelRequested = true };
        }
    }
}