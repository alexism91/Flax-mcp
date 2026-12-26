using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using FlaxEditor;
using FlaxEditor.Content;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Content browser and asset management commands.
    /// </summary>
    public static class AssetHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("asset.list", List);
            bridge.Register("asset.info", Info);
            bridge.Register("asset.import", Import);
            bridge.Register("asset.create", Create);
            bridge.Register("asset.delete", Delete);
            bridge.Register("asset.move", Move);
            bridge.Register("material.assign", AssignMaterial);
            bridge.Register("material.set_parameter", SetMaterialParameter);
        }

        private static ContentFolder ResolveFolder(string path)
        {
            var db = Editor.Instance.ContentDatabase;
            if (string.IsNullOrEmpty(path))
                return db.Game.Content.Folder;
            var normalized = JsonHelper.NormalizePath(path);
            var item = db.Find(normalized);
            if (item is ContentFolder folder)
                return folder;
            throw new McpException($"Content folder not found: '{path}'");
        }

        private static object List(JObject args)
        {
            var folder = ResolveFolder(JsonHelper.Str(args, "folder"));
            bool recursive = JsonHelper.Bool(args, "recursive", true);
            var itemType = JsonHelper.Str(args, "itemType");
            var typeFilter = JsonHelper.Str(args, "type");
            int limit = JsonHelper.Int(args, "limit", 500);
            var results = new JArray();

            void Walk(ContentFolder f)
            {
                foreach (var child in f.Children)
                {
                    if (results.Count >= limit) return;
                    bool match = true;
                    if (!string.IsNullOrEmpty(itemType) && !string.Equals(child.ItemType.ToString(), itemType, StringComparison.OrdinalIgnoreCase))
                        match = false;
                    if (match && !string.IsNullOrEmpty(typeFilter))
                    {
                        var tn = (child as AssetItem)?.TypeName ?? string.Empty;
                        if (tn.IndexOf(typeFilter, StringComparison.OrdinalIgnoreCase) < 0)
                            match = false;
                    }
                    if (match)
                        results.Add(JsonHelper.ToJson(child));
                    if (recursive && child is ContentFolder sub)
                        Walk(sub);
                }
            }
            Walk(folder);
            return new JObject { ["folder"] = folder.Path, ["items"] = results, ["count"] = results.Count, ["limit"] = limit };
        }

        private static object Info(JObject args)
        {
            var token = args["id"] ?? args["path"];
            if (token == null) throw new McpException("Missing 'id' or 'path'.");
            var id = JsonHelper.ResolveAssetGuid(token);
            if (!Content.GetAssetInfo(id, out var info))
                throw new McpException($"Asset not found: {id}");
            var asset = Content.GetAsset(id);
            var obj = new JObject
            {
                ["id"] = info.ID.ToString(),
                ["path"] = info.Path,
                ["typeName"] = info.TypeName,
                ["isLoaded"] = asset?.IsLoaded ?? false,
            };
            if (asset is BinaryAsset binary)
                obj["importPath"] = binary.ImportPath;
            var refs = Editor.GetAssetReferences(id);
            if (refs != null && refs.Length > 0)
            {
                var arr = new JArray();
                foreach (var r in refs)
                {
                    arr.Add(Content.GetAssetInfo(r, out var ri) ? (JToken)new JValue(ri.Path) : r.ToString());
                }
                obj["references"] = arr;
            }
            return obj;
        }

        private static object Import(JObject args)
        {
            var sourcePath = JsonHelper.Str(args, "sourcePath");
            if (string.IsNullOrEmpty(sourcePath)) throw new McpException("Missing 'sourcePath' (file to import).");
            sourcePath = Path.GetFullPath(sourcePath);
            if (!File.Exists(sourcePath)) throw new McpException($"Source file not found: {sourcePath}");
            var targetFolder = ResolveFolder(JsonHelper.Str(args, "targetFolder"));
            // Register the files written just before, otherwise they would be reported as imported.
            Editor.Instance.ContentDatabase.RefreshFolder(targetFolder, false);
            var before = new HashSet<string>(targetFolder.Children.Select(c => c.Path), StringComparer.OrdinalIgnoreCase);
            Editor.Instance.ContentImporting.Import(sourcePath, targetFolder, true, null);

            return new PendingResult
            {
                Wait = () =>
                {
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 120000)
                    {
                        bool importing = (bool)McpBridge.RunOnMain(() => Editor.Instance.ContentImporting.IsImporting);
                        if (!importing) break;
                        Thread.Sleep(250);
                    }
                    Thread.Sleep(300);
                    var imported = (JArray)McpBridge.RunOnMain(() =>
                    {
                        Editor.Instance.ContentDatabase.RefreshFolder(targetFolder, false);
                        var arr = new JArray();
                        foreach (var child in targetFolder.Children)
                        {
                            if (!before.Contains(child.Path))
                                arr.Add(JsonHelper.ToJson(child));
                        }
                        return arr;
                    });
                    return new JObject
                    {
                        ["sourcePath"] = sourcePath,
                        ["targetFolder"] = targetFolder.Path,
                        ["imported"] = imported,
                    };
                },
            };
        }

        private static string NormalizeTypeName(string s)
        {
            return (s ?? string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
        }

        private static object Create(JObject args)
        {
            var typeName = JsonHelper.Str(args, "type");
            if (string.IsNullOrEmpty(typeName)) throw new McpException("Missing 'type' (Material, MaterialInstance, ParticleEmitter, ParticleSystem, Animation, AnimationGraph, CollisionData, SceneAnimation, ...).");
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path)) throw new McpException("Missing 'path' (e.g. Content/Materials/MyMaterial.flax).");
            path = JsonHelper.NormalizePath(path);

            // Create through the registered content proxy (supports plugin asset types too).
            var db = Editor.Instance.ContentDatabase;
            var targetFolder = ResolveFolder(JsonHelper.Str(args, "folder"));
            ContentProxy proxy = null;
            var available = new List<string>();
            foreach (var p in db.Proxy)
            {
                if (!p.CanCreate(targetFolder)) continue;
                if (!available.Contains(p.NewItemName)) available.Add(p.NewItemName);
                if (proxy == null && NormalizeTypeName(p.NewItemName) == NormalizeTypeName(typeName))
                    proxy = p;
            }
            if (proxy == null)
                throw new McpException($"Unknown asset type '{typeName}'. Available types: {string.Join(", ", available)}");
            if (File.Exists(path))
                throw new McpException($"File already exists: {path}");
            proxy.Create(path, args["arg"]?.ToObject<object>());
            db.RefreshFolder(targetFolder, false);
            if (!Content.GetAssetInfo(path, out var info))
                throw new McpException($"Asset file was not created: {path}");
            return new { id = info.ID.ToString(), path, typeName = proxy.NewItemName };
        }

        private static object Delete(JObject args)
        {
            var token = args["id"] ?? args["path"];
            if (token == null) throw new McpException("Missing 'id' or 'path'.");
            var id = JsonHelper.ResolveAssetGuid(token);
            var item = Editor.Instance.ContentDatabase.Find(id);
            if (item == null) throw new McpException($"Content item not found: {id}");
            var path = item.Path;
            Editor.Instance.ContentDatabase.Delete(item, true);
            return new { deleted = path };
        }

        private static object Move(JObject args)
        {
            var token = args["id"] ?? args["path"];
            var newPath = JsonHelper.Str(args, "newPath");
            if (token == null || string.IsNullOrEmpty(newPath)) throw new McpException("Missing 'id'/'path' or 'newPath'.");
            var id = JsonHelper.ResolveAssetGuid(token);
            var item = Editor.Instance.ContentDatabase.Find(id);
            if (item == null) throw new McpException($"Content item not found: {id}");
            newPath = JsonHelper.NormalizePath(newPath);
            Editor.Instance.ContentDatabase.Move(item, newPath);
            return new { moved = newPath };
        }

        private static object AssignMaterial(JObject args)
        {
            var actorToken = args["actorId"] ?? args["id"];
            if (actorToken == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(actorToken);
            if (!(actor is ModelInstanceActor modelActor))
                throw new McpException($"Actor '{actor.Name}' is not a model actor (StaticModel/AnimatedModel).");
            var materialToken = args["material"] ?? args["materialPath"] ?? args["materialId"];
            if (materialToken == null) throw new McpException("Missing 'material' (asset path or GUID).");
            var material = JsonHelper.LoadAsset(materialToken, typeof(MaterialBase)) as MaterialBase;
            int entryIndex = JsonHelper.Int(args, "entryIndex", 0);
            Editor.Instance.Undo.RecordAction(modelActor, "MCP: Assign Material", () => modelActor.SetMaterial(entryIndex, material));
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new { assigned = true, entryIndex, material = material.Path };
        }

        private static object SetMaterialParameter(JObject args)
        {
            var materialToken = args["material"] ?? args["materialPath"] ?? args["materialId"];
            if (materialToken == null) throw new McpException("Missing 'material' (asset path or GUID).");
            var material = JsonHelper.LoadAsset(materialToken, typeof(MaterialBase)) as MaterialBase;
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing parameter 'name'.");
            var value = args["value"];
            var current = material.GetParameterValue(name);
            object converted = current != null
                ? JsonHelper.FromJson(value, current.GetType())
                : value?.ToObject<object>();
            material.SetParameterValue(name, converted, true);
            return new JObject { ["name"] = name, ["value"] = JsonHelper.ToJson(material.GetParameterValue(name)) };
        }
    }
}