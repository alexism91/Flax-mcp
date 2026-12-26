using System;
using System.Linq;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Scene management commands.
    /// </summary>
    public static class SceneHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("scene.list", List);
            bridge.Register("scene.open", Open);
            bridge.Register("scene.close", Close);
            bridge.Register("scene.save", Save);
            bridge.Register("scene.create", Create);
            bridge.Register("scene.hierarchy", Hierarchy);
            bridge.Register("scene.reload", Reload);
        }

        private static object List(JObject args)
        {
            var editor = Editor.Instance;
            var arr = new JArray();
            foreach (var scene in Level.Scenes)
            {
                arr.Add(new JObject
                {
                    ["id"] = scene.ID.ToString(),
                    ["name"] = scene.Name,
                    ["path"] = scene.Path,
                    ["isEdited"] = editor.Scene.IsEdited(scene),
                    ["actorsCount"] = CountActors(scene),
                });
            }
            return arr;
        }

        private static int CountActors(Actor root)
        {
            int count = 0;
            foreach (var child in root.Children)
                count += 1 + CountActors(child);
            return count;
        }

        private static object Open(JObject args)
        {
            Guid id;
            var idToken = args["id"];
            var path = JsonHelper.Str(args, "path");
            if (idToken != null && Guid.TryParse(idToken.Value<string>(), out var parsed))
                id = parsed;
            else if (!string.IsNullOrEmpty(path))
                id = JsonHelper.ResolveAssetGuid(path);
            else
                throw new McpException("Provide 'id' (scene asset GUID) or 'path' (scene asset path).");
            bool additive = JsonHelper.Bool(args, "additive");
            Editor.Instance.Scene.OpenScene(id, additive);
            return new { opened = id.ToString(), additive };
        }

        private static object Close(JObject args)
        {
            var scene = ActorResolver.ResolveScene(JsonHelper.Str(args, "id") ?? JsonHelper.Str(args, "name") ?? JsonHelper.Str(args, "path"));
            var id = scene.ID;
            Editor.Instance.Scene.CloseScene(scene);
            return new { closed = id.ToString() };
        }

        private static object Save(JObject args)
        {
            var editor = Editor.Instance;
            var idStr = JsonHelper.Str(args, "id") ?? JsonHelper.Str(args, "name") ?? JsonHelper.Str(args, "path");
            if (JsonHelper.Bool(args, "all") || string.IsNullOrEmpty(idStr))
            {
                editor.Scene.SaveScenes();
                return new { saved = "all" };
            }
            var scene = ActorResolver.ResolveScene(idStr);
            editor.Scene.SaveScene(scene);
            return new { saved = scene.ID.ToString() };
        }

        private static object Create(JObject args)
        {
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path))
                throw new McpException("Missing 'path' for the new scene asset (e.g. Content/Scenes/MyScene.flax).");
            path = JsonHelper.NormalizePath(path);
            // Flax scene assets use the .scene extension.
            if (path.EndsWith(".flax", StringComparison.OrdinalIgnoreCase))
                path = path.Substring(0, path.Length - 5) + ".scene";
            else if (!path.EndsWith(".scene", StringComparison.OrdinalIgnoreCase))
                path += ".scene";
            var editor = Editor.Instance;
            editor.Scene.CreateSceneFile(path);
            if (!Content.GetAssetInfo(path, out var info))
            {
                editor.ContentDatabase.Rebuild(true);
                if (!Content.GetAssetInfo(path, out info))
                    throw new McpException($"Scene file created but asset not found: {path}");
            }
            if (JsonHelper.Bool(args, "open", true))
                editor.Scene.OpenScene(info.ID, false);
            return new { id = info.ID.ToString(), path };
        }

        private static object Hierarchy(JObject args)
        {
            int depth = JsonHelper.Int(args, "depth", 8);
            bool includeScripts = JsonHelper.Bool(args, "includeScripts", true);
            int limit = JsonHelper.Int(args, "limit", 2000);
            int count = 0;

            JObject Node(Actor a, int d)
            {
                count++;
                var o = JsonHelper.ActorJson(a);
                if (includeScripts && a.ScriptsCount > 0)
                    o["scripts"] = new JArray(a.Scripts.Select(s => JsonHelper.ToJson(s)));
                if (d > 0 && a.ChildrenCount > 0 && count < limit)
                {
                    var children = new JArray();
                    foreach (var child in a.Children)
                    {
                        if (count >= limit) break;
                        children.Add(Node(child, d - 1));
                    }
                    o["children"] = children;
                }
                return o;
            }

            var rootId = JsonHelper.Str(args, "rootId");
            var sceneId = JsonHelper.Str(args, "sceneId");
            var arr = new JArray();
            if (!string.IsNullOrEmpty(rootId))
            {
                var root = ActorResolver.Resolve(rootId);
                arr.Add(Node(root, depth));
            }
            else if (!string.IsNullOrEmpty(sceneId))
            {
                var scene = ActorResolver.ResolveScene(sceneId);
                arr.Add(Node(scene, depth));
            }
            else
            {
                foreach (var scene in Level.Scenes)
                {
                    if (count >= limit) break;
                    arr.Add(Node(scene, depth));
                }
            }
            return new JObject { ["tree"] = arr, ["nodes"] = count, ["truncated"] = count >= limit };
        }

        private static object Reload(JObject args)
        {
            Editor.Instance.Scene.ReloadScenes();
            return new { reloaded = true };
        }
    }
}