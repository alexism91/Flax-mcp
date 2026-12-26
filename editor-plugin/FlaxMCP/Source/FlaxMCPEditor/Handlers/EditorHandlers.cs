using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Editor state, play mode, undo/redo, screenshots and logs.
    /// </summary>
    public static class EditorHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("editor.state", State);
            bridge.Register("editor.play", Play);
            bridge.Register("editor.stop", Stop);
            bridge.Register("editor.pause", Pause);
            bridge.Register("editor.step", Step);
            bridge.Register("editor.undo", Undo);
            bridge.Register("editor.redo", Redo);
            bridge.Register("editor.screenshot", Screenshot);
            bridge.Register("editor.logs", Logs);
            bridge.Register("editor.set_time_scale", SetTimeScale);
            bridge.Register("editor.refresh_assets", RefreshAssets);
            bridge.Register("editor.bake_lightmaps", BakeLightmaps);
            bridge.Register("editor.build_navmesh", BuildNavMesh);
            bridge.Register("editor.build_csg", BuildCSG);
        }

        private static object State(JObject args)
        {
            var editor = Editor.Instance;
            var selection = new JArray();
            foreach (var node in editor.SceneEditing.Selection)
            {
                if (node is FlaxEditor.SceneGraph.ActorNode an && an.Actor != null)
                    selection.Add(JsonHelper.ActorJson(an.Actor));
            }
            var scenes = new JArray();
            foreach (var scene in Level.Scenes)
                scenes.Add(new JObject { ["id"] = scene.ID.ToString(), ["name"] = scene.Name, ["isEdited"] = editor.Scene.IsEdited(scene) });
            var obj = new JObject
            {
                ["isPlayMode"] = Editor.IsPlayMode,
                ["isPaused"] = Time.GamePaused,
                ["timeScale"] = Time.TimeScale,
                ["updateFPS"] = Time.UpdateFPS,
                ["drawFPS"] = Time.DrawFPS,
                ["isCompiling"] = ScriptsBuilder.IsCompiling,
                ["selection"] = selection,
                ["scenes"] = scenes,
            };
            // Some history/simulation getters can throw when the editor is in transitional states; report them as null.
            obj["isPlayModeRequested"] = Safe(() => editor.Simulation.IsPlayModeRequested);
            obj["canUndo"] = Safe(() => editor.Undo.CanUndo);
            obj["canRedo"] = Safe(() => editor.Undo.CanRedo);
            obj["firstUndoName"] = Safe(() => editor.Undo.FirstUndoName);
            obj["firstRedoName"] = Safe(() => editor.Undo.FirstRedoName);
            return obj;
        }

        private static JToken Safe(Func<object> getter)
        {
            try { return JsonHelper.ToJson(getter()); }
            catch { return JValue.CreateNull(); }
        }

        private static object Play(JObject args)
        {
            var mode = JsonHelper.Str(args, "mode", "scenes");
            var simulation = Editor.Instance.Simulation;
            if (string.Equals(mode, "game", StringComparison.OrdinalIgnoreCase))
                simulation.RequestStartPlayGame();
            else
                simulation.RequestStartPlayScenes();
            return new { requested = mode };
        }

        private static object Stop(JObject args)
        {
            Editor.Instance.Simulation.RequestStopPlay();
            return new { stopRequested = true };
        }

        private static object Pause(JObject args)
        {
            if (args["paused"] != null)
                Time.GamePaused = JsonHelper.Bool(args, "paused");
            else
                Editor.Instance.Simulation.RequestResumeOrPause();
            return new { isPaused = Time.GamePaused };
        }

        private static object Step(JObject args)
        {
            Editor.Instance.Simulation.RequestPlayOneFrame();
            return new { stepRequested = true };
        }

        private static object Undo(JObject args)
        {
            Editor.Instance.PerformUndo();
            return new { canUndo = Editor.Instance.Undo.CanUndo, canRedo = Editor.Instance.Undo.CanRedo };
        }

        private static object Redo(JObject args)
        {
            Editor.Instance.PerformRedo();
            return new { canUndo = Editor.Instance.Undo.CanUndo, canRedo = Editor.Instance.Undo.CanRedo };
        }

        private static object Screenshot(JObject args)
        {
            var mode = JsonHelper.Str(args, "mode", "viewport");
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path))
                path = StringUtils.CombinePaths(Globals.ProjectCacheFolder, "mcp", $"screenshot-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.png");
            path = JsonHelper.NormalizePath(path);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var editor = Editor.Instance;
            switch (mode.ToLowerInvariant())
            {
                case "viewport":
                    editor.Windows.EditWin.Viewport.TakeScreenshot(path);
                    break;
                case "game":
                    editor.Windows.GameWin.TakeScreenshot(path);
                    break;
                case "screen":
                    FlaxEngine.Screenshot.Capture(path);
                    break;
                default:
                    throw new McpException($"Unknown screenshot mode '{mode}' (viewport, game, screen).");
            }
            return new PendingResult
            {
                Wait = () =>
                {
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 20000)
                    {
                        if (File.Exists(path))
                        {
                            var len = new FileInfo(path).Length;
                            if (len > 0)
                                return new JObject { ["path"] = path, ["sizeBytes"] = len, ["mode"] = mode };
                        }
                        Thread.Sleep(100);
                    }
                    throw new McpException("Screenshot file was not created in time: " + path);
                },
            };
        }

        private static object Logs(JObject args)
        {
            int count = JsonHelper.Int(args, "count", 100);
            var level = JsonHelper.Str(args, "level");
            var entries = McpLog.Get(count, level);
            var arr = new JArray();
            foreach (var e in entries)
            {
                arr.Add(new JObject
                {
                    ["time"] = e.Time.ToString("o"),
                    ["level"] = e.Level.ToString(),
                    ["message"] = e.Message,
                });
            }
            return arr;
        }

        private static object SetTimeScale(JObject args)
        {
            Time.TimeScale = JsonHelper.Float(args, "scale", 1.0f);
            return new { timeScale = Time.TimeScale };
        }

        private static object RefreshAssets(JObject args)
        {
            var db = Editor.Instance.ContentDatabase;
            db.RefreshFolder(db.Game.Content.Folder, true);
            return new { refreshed = true };
        }

        private static object BakeLightmaps(JObject args)
        {
            Editor.Instance.BakeLightmapsOrCancel();
            return new { triggered = true, note = "Baking runs asynchronously; toggles start/cancel." };
        }

        private static object BuildNavMesh(JObject args)
        {
            Editor.Instance.BuildNavMesh();
            return new { triggered = true };
        }

        private static object BuildCSG(JObject args)
        {
            Editor.Instance.BuildCSG();
            return new { triggered = true };
        }
    }
}