using System;
using System.Collections.Generic;
using System.Linq;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Actor creation, edition and hierarchy commands.
    /// </summary>
    public static class ActorHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("actor.spawn", Spawn);
            bridge.Register("actor.delete", Delete);
            bridge.Register("actor.get", Get);
            bridge.Register("actor.find", Find);
            bridge.Register("actor.set_transform", SetTransform);
            bridge.Register("actor.rename", Rename);
            bridge.Register("actor.reparent", Reparent);
            bridge.Register("actor.duplicate", Duplicate);
            bridge.Register("actor.set_active", SetActive);
            bridge.Register("actor.set_property", SetProperty);
            bridge.Register("actor.get_property", GetProperty);
            bridge.Register("actor.look_at", LookAt);
            bridge.Register("actor.focus", Focus);
            bridge.Register("actor.select", Select);
            bridge.Register("actor.get_selection", GetSelection);
            bridge.Register("actor.add_script", AddScript);
            bridge.Register("actor.remove_script", RemoveScript);
            bridge.Register("actor.create_prefab", CreatePrefab);
            bridge.Register("actor.spawn_prefab", SpawnPrefab);
            bridge.Register("actor.apply_prefab", ApplyPrefab);
            bridge.Register("actor.break_prefab_link", BreakPrefabLink);
        }

        private static Actor ResolveArg(JObject args)
        {
            var token = args["id"] ?? args["actor"] ?? args["actorId"];
            if (token == null)
                throw new McpException("Missing actor reference ('id').");
            return ActorResolver.Resolve(token);
        }

        private static object Spawn(JObject args)
        {
            var typeName = JsonHelper.Str(args, "type", "empty");
            var actor = CreateActor(typeName, out var primitive);
            var name = JsonHelper.Str(args, "name");
            if (!string.IsNullOrEmpty(name))
                actor.Name = name;

            var editor = Editor.Instance;
            var parent = args["parent"] != null ? ActorResolver.Resolve(args["parent"]) : null;
            editor.SceneEditing.Spawn(actor, parent, -1, false);

            bool local = JsonHelper.Bool(args, "local");
            var t = local ? actor.LocalTransform : actor.Transform;
            if (args["position"] != null) t.Translation = JsonHelper.Vec3(args["position"]);
            if (args["rotation"] != null) t.Orientation = JsonHelper.Euler(args["rotation"]);
            if (args["orientation"] != null) t.Orientation = JsonHelper.Quat(args["orientation"]);
            if (args["scale"] != null) t.Scale = JsonHelper.Vec3(args["scale"]);
            if (local) actor.LocalTransform = t;
            else actor.Transform = t;

            if (primitive != null && JsonHelper.Bool(args, "collider", true))
                AddPrimitiveCollider(actor, primitive);

            if (actor.Scene != null)
                editor.Scene.MarkSceneEdited(actor.Scene);

            return new JObject
            {
                ["actor"] = JsonHelper.ActorJson(actor),
                ["transform"] = JsonHelper.ToJson(actor.Transform),
            };
        }

        private static Actor CreateActor(string typeName, out string primitive)
        {
            primitive = null;
            var key = typeName.Trim();
            switch (key.ToLowerInvariant())
            {
                case "empty":
                    return new EmptyActor();
                case "cube":
                case "sphere":
                case "plane":
                case "cylinder":
                case "capsule":
                case "cone":
                    primitive = char.ToUpperInvariant(key[0]) + key.Substring(1).ToLowerInvariant();
                    var modelPath = StringUtils.CombinePaths(Globals.EngineContentFolder, "Editor/Primitives/" + primitive + ".flax");
                    var model = Content.Load<Model>(modelPath, 10000);
                    if (model == null)
                        throw new McpException($"Failed to load primitive model: {modelPath}");
                    return new StaticModel { Model = model, Name = primitive };
                case "pointlight":
                case "point light":
                    return new PointLight();
                case "spotlight":
                case "spot light":
                    return new SpotLight();
                case "directionallight":
                case "directional light":
                case "sun":
                    return new DirectionalLight();
                case "camera":
                    return new Camera();
                case "sky":
                    return new Sky();
                case "skybox":
                    return new Skybox();
                case "decal":
                    return new Decal();
                case "particleeffect":
                case "particles":
                    return new ParticleEffect();
                case "textrender":
                case "text":
                    return new TextRender();
                case "uicanvas":
                case "ui":
                    return new UICanvas();
                case "audiosource":
                case "audio":
                    return new AudioSource();
                case "rigidbody":
                    return new RigidBody();
                case "boxcollider":
                    return new BoxCollider();
                case "spherecollider":
                    return new SphereCollider();
                case "capsulecollider":
                    return new CapsuleCollider();
                case "meshcollider":
                    return new MeshCollider();
                case "charactercontroller":
                    return new CharacterController();
                case "environmentprobe":
                    return new EnvironmentProbe();
                case "postfxvolume":
                case "postprocess":
                    return new PostFxVolume();
                case "animatedmodel":
                    return new AnimatedModel();
                case "terrain":
                    return new Terrain();
                case "foliage":
                    return new Foliage();
                case "spline":
                    return new Spline();
                case "navmesh":
                    return new NavMesh();
            }

            var type = TypeCache.FindActorType(key);
            if (type == null)
                throw new McpException($"Unknown actor type '{typeName}'. Use a preset (empty, cube, sphere, plane, cylinder, capsule, cone, pointLight, spotLight, directionalLight, camera, sky, skybox, decal, particleEffect, textRender, uiCanvas, audioSource, rigidBody, boxCollider, sphereCollider, capsuleCollider, meshCollider, characterController, environmentProbe, postFxVolume, animatedModel, terrain, foliage, spline, navMesh) or an actor type name (e.g. FlaxEngine.StaticModel or a game actor class).");
            var actor = FlaxEngine.Object.New(type) as Actor;
            if (actor == null)
                throw new McpException($"Type '{typeName}' is not an Actor.");
            return actor;
        }

        private static void AddPrimitiveCollider(Actor actor, string primitive)
        {
            switch (primitive)
            {
                case "Cube":
                    actor.AddChild<BoxCollider>().Size = new Float3(100, 100, 100);
                    break;
                case "Plane":
                    actor.AddChild<BoxCollider>().Size = new Float3(100, 1, 100);
                    break;
                case "Sphere":
                    actor.AddChild<SphereCollider>().Radius = 50;
                    break;
                case "Capsule":
                case "Cylinder":
                case "Cone":
                    var capsule = actor.AddChild<CapsuleCollider>();
                    capsule.Radius = 50;
                    capsule.Height = 100;
                    break;
            }
        }

        private static object Delete(JObject args)
        {
            var token = args["id"] ?? args["actor"] ?? args["actorId"];
            if (token != null && Guid.TryParse(token.Value<string>(), out var goneId) && Level.FindActor(goneId) == null)
                return new { deleted = goneId.ToString(), alreadyGone = true };
            var actor = ResolveArg(args);
            var id = actor.ID;
            // Use the standard editor deletion path so the action is recorded in undo history
            // and object ids are remapped when the deletion is undone.
            var editing = Editor.Instance.SceneEditing;
            editing.Select(actor);
            if (editing.HasSthSelected)
                editing.Delete();
            else
                FlaxEngine.Object.Destroy(actor);
            return new { deleted = id.ToString() };
        }

        private static object Get(JObject args)
        {
            var actor = ResolveArg(args);
            var obj = JsonHelper.ActorJson(actor);
            obj["isActiveInHierarchy"] = actor.IsActiveInHierarchy;
            obj["tag"] = actor.Tags.Length > 0 ? actor.Tags[0].ToString() : null;
            obj["tags"] = new JArray(actor.Tags.Select(t => t.ToString()));
            obj["layer"] = actor.Layer;
            obj["layerName"] = actor.LayerName;
            obj["staticFlags"] = actor.StaticFlags.ToString();
            obj["hideFlags"] = actor.HideFlags.ToString();
            obj["isPrefabRoot"] = actor.IsPrefabRoot;
            obj["prefabId"] = actor.PrefabID.ToString();
            obj["transform"] = JsonHelper.ToJson(actor.Transform);
            obj["localTransform"] = JsonHelper.ToJson(actor.LocalTransform);
            obj["children"] = new JArray(actor.Children.Select(c => JsonHelper.ActorJson(c)));
            obj["scripts"] = new JArray(actor.Scripts.Select(s => JsonHelper.ToJson(s)));
            if (JsonHelper.Bool(args, "includeBounds"))
                obj["bounds"] = JsonHelper.ToJson(actor.BoundingBoxWithChildren);
            return obj;
        }

        private static object Find(JObject args)
        {
            var name = JsonHelper.Str(args, "name");
            var type = JsonHelper.Str(args, "type");
            var tag = JsonHelper.Str(args, "tag");
            bool activeOnly = JsonHelper.Bool(args, "activeOnly");
            int limit = JsonHelper.Int(args, "limit", 200);
            var sceneId = JsonHelper.GuidOpt(args, "sceneId");

            IEnumerable<Actor> roots;
            if (sceneId.HasValue)
            {
                var scene = Level.FindScene(sceneId.Value);
                if (scene == null) throw new McpException($"Scene not loaded: {sceneId.Value}");
                roots = new Actor[] { scene };
            }
            else
            {
                roots = Level.Scenes;
            }

            var results = new JArray();
            void Walk(Actor a)
            {
                if (results.Count >= limit) return;
                bool match = true;
                if (!string.IsNullOrEmpty(name) && a.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) match = false;
                if (match && !string.IsNullOrEmpty(type))
                {
                    var t = a.GetType();
                    if (!string.Equals(t.Name, type, StringComparison.OrdinalIgnoreCase) && !string.Equals(t.FullName, type, StringComparison.OrdinalIgnoreCase))
                        match = false;
                }
                if (match && !string.IsNullOrEmpty(tag) && !a.HasTag(tag)) match = false;
                if (match && activeOnly && !a.IsActiveInHierarchy) match = false;
                if (match && !(a is Scene)) results.Add(JsonHelper.ActorJson(a));
                foreach (var child in a.Children)
                {
                    if (results.Count >= limit) break;
                    Walk(child);
                }
            }
            foreach (var root in roots)
                Walk(root);
            return new JObject { ["actors"] = results, ["count"] = results.Count, ["limit"] = limit };
        }

        private static void ApplyTransform(Actor actor, JObject args)
        {
            bool local = JsonHelper.Bool(args, "local");
            var t = local ? actor.LocalTransform : actor.Transform;
            if (args["position"] != null) t.Translation = JsonHelper.Vec3(args["position"]);
            if (args["rotation"] != null) t.Orientation = JsonHelper.Euler(args["rotation"]);
            if (args["orientation"] != null) t.Orientation = JsonHelper.Quat(args["orientation"]);
            if (args["scale"] != null) t.Scale = JsonHelper.Vec3(args["scale"]);
            if (local) actor.LocalTransform = t;
            else actor.Transform = t;
        }

        private static object SetTransform(JObject args)
        {
            var actor = ResolveArg(args);
            Editor.Instance.Undo.RecordAction(actor, "MCP: Transform", () => ApplyTransform(actor, args));
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new JObject { ["id"] = actor.ID.ToString(), ["transform"] = JsonHelper.ToJson(actor.Transform), ["localTransform"] = JsonHelper.ToJson(actor.LocalTransform) };
        }

        private static object Rename(JObject args)
        {
            var actor = ResolveArg(args);
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing 'name'.");
            Editor.Instance.Undo.RecordAction(actor, "MCP: Rename", () => actor.Name = name);
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return JsonHelper.ActorJson(actor);
        }

        private static object Reparent(JObject args)
        {
            var actor = ResolveArg(args);
            var parent = args["parent"] != null ? ActorResolver.Resolve(args["parent"]) : null;
            bool worldPositionStays = JsonHelper.Bool(args, "worldPositionStays", true);
            if (parent != null && (parent == actor || parent.HasActorInHierarchy(actor)))
                throw new McpException("Cannot parent an actor to itself or to one of its descendants.");
            Editor.Instance.Undo.RecordAction(actor, "MCP: Reparent", () => actor.SetParent(parent, worldPositionStays, false));
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return JsonHelper.ActorJson(actor);
        }

        private static object Duplicate(JObject args)
        {
            var actor = ResolveArg(args);
            var clone = actor.Clone();
            var name = JsonHelper.Str(args, "name");
            if (!string.IsNullOrEmpty(name)) clone.Name = name;
            Editor.Instance.SceneEditing.Spawn(clone, actor.Parent, -1, false);
            if (clone.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(clone.Scene);
            return JsonHelper.ActorJson(clone);
        }

        private static object SetActive(JObject args)
        {
            var actor = ResolveArg(args);
            bool active = JsonHelper.Bool(args, "active", true);
            Editor.Instance.Undo.RecordAction(actor, "MCP: Set Active", () => actor.IsActive = active);
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new { id = actor.ID.ToString(), isActive = actor.IsActive };
        }

        private static object SetProperty(JObject args)
        {
            var actor = ResolveArg(args);
            var property = JsonHelper.Str(args, "property");
            if (string.IsNullOrEmpty(property)) throw new McpException("Missing 'property'.");
            var value = args["value"];
            Editor.Instance.Undo.RecordAction(actor, "MCP: Set " + property, () => Reflect.Set(actor, property, value));
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new JObject { ["id"] = actor.ID.ToString(), ["property"] = property, ["value"] = Reflect.Get(actor, property) };
        }

        private static object GetProperty(JObject args)
        {
            var actor = ResolveArg(args);
            var property = JsonHelper.Str(args, "property");
            if (string.IsNullOrEmpty(property))
                return Reflect.ListProperties(actor, JsonHelper.Bool(args, "includeValues"));
            return new JObject { ["property"] = property, ["value"] = Reflect.Get(actor, property) };
        }

        private static object LookAt(JObject args)
        {
            var actor = ResolveArg(args);
            var target = JsonHelper.Vec3(args["target"]);
            Editor.Instance.Undo.RecordAction(actor, "MCP: Look At", () => actor.LookAt(target));
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new JObject { ["id"] = actor.ID.ToString(), ["transform"] = JsonHelper.ToJson(actor.Transform) };
        }

        private static object Focus(JObject args)
        {
            var actor = ResolveArg(args);
            var viewport = Editor.Instance.Windows.EditWin.Viewport;
            viewport.ViewportCamera.ShowActor(actor);
            return new { focused = actor.ID.ToString() };
        }

        private static object Select(JObject args)
        {
            var actor = ResolveArg(args);
            bool additive = JsonHelper.Bool(args, "additive");
            var editing = Editor.Instance.SceneEditing;
            if (additive)
            {
                var node = Editor.Instance.Scene.GetActorNode(actor);
                if (node != null)
                    editing.Select(node, true);
            }
            else
            {
                editing.Select(actor);
            }
            return new { selected = actor.ID.ToString() };
        }

        private static object GetSelection(JObject args)
        {
            var arr = new JArray();
            foreach (var node in Editor.Instance.SceneEditing.Selection)
            {
                if (node is FlaxEditor.SceneGraph.ActorNode actorNode && actorNode.Actor != null)
                    arr.Add(JsonHelper.ActorJson(actorNode.Actor));
            }
            return arr;
        }

        private static object AddScript(JObject args)
        {
            var actor = ResolveArg(args);
            var scriptName = JsonHelper.Str(args, "script") ?? JsonHelper.Str(args, "type");
            if (string.IsNullOrEmpty(scriptName)) throw new McpException("Missing 'script' (script type name).");
            var type = TypeCache.FindScriptType(scriptName);
            if (type == null) throw new McpException($"Script type '{scriptName}' not found. Create and compile it first (script.create / script.compile).");
            Script script = null;
            Editor.Instance.Undo.RecordAction(actor, "MCP: Add Script", () => script = actor.AddScript(type));
            if (script == null) throw new McpException($"Failed to add script '{scriptName}'.");
            if (args["properties"] is JObject props)
            {
                foreach (var prop in props.Properties())
                    Reflect.Set(script, prop.Name, prop.Value);
            }
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return JsonHelper.ToJson(script);
        }

        private static object RemoveScript(JObject args)
        {
            var actor = ResolveArg(args);
            Script script = null;
            var scriptId = JsonHelper.GuidOpt(args, "scriptId");
            if (scriptId.HasValue)
            {
                var id = scriptId.Value;
                script = FlaxEngine.Object.TryFind<Script>(ref id);
                if (script == null || script.Actor != actor)
                    throw new McpException($"Script {id} not found on actor '{actor.Name}'.");
            }
            else
            {
                var scriptName = JsonHelper.Str(args, "script") ?? JsonHelper.Str(args, "type");
                if (string.IsNullOrEmpty(scriptName)) throw new McpException("Missing 'scriptId' or 'script'.");
                var type = TypeCache.FindScriptType(scriptName);
                if (type == null) throw new McpException($"Script type '{scriptName}' not found.");
                script = actor.GetScript(type);
                if (script == null) throw new McpException($"Actor '{actor.Name}' has no script '{scriptName}'.");
            }
            var sid = script.ID;
            FlaxEngine.Object.Destroy(script);
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new { removed = sid.ToString() };
        }

        private static object CreatePrefab(JObject args)
        {
            var actor = ResolveArg(args);
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path)) throw new McpException("Missing 'path' for the prefab asset (e.g. Content/Prefabs/MyPrefab.prefab).");
            path = JsonHelper.NormalizePath(path);
            // Flax prefabs are JSON assets with the .prefab extension: the engine cannot load them back from a .flax file.
            if (path.EndsWith(".flax", StringComparison.OrdinalIgnoreCase))
                path = path.Substring(0, path.Length - 5) + ".prefab";
            else if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                path += ".prefab";
            bool autoLink = JsonHelper.Bool(args, "autoLink", true);
            // The engine bool is unreliable (returns false even on success); verify on disk instead.
            PrefabManager.CreatePrefab(actor, path, autoLink);
            if (!System.IO.File.Exists(path))
                throw new McpException("Prefab creation failed (no file written).");
            // Make the new file known to the editor right away.
            var db = Editor.Instance.ContentDatabase;
            var folder = db.Find(StringUtils.NormalizePath(System.IO.Path.GetDirectoryName(path)));
            if (folder != null)
                db.RefreshFolder(folder, false);
            if (!Content.GetAssetInfo(path, out var info))
            {
                db.Rebuild(true);
                Content.GetAssetInfo(path, out info);
            }
            return new { path, id = info.ID.ToString() };
        }

        private static object SpawnPrefab(JObject args)
        {
            var prefabToken = args["prefab"] ?? args["path"] ?? args["id"];
            if (prefabToken == null) throw new McpException("Missing 'prefab' (asset path or GUID).");
            var prefab = JsonHelper.LoadAsset(prefabToken, typeof(Prefab)) as Prefab;
            var t = Transform.Identity;
            if (args["position"] != null) t.Translation = JsonHelper.Vec3(args["position"]);
            if (args["rotation"] != null) t.Orientation = JsonHelper.Euler(args["rotation"]);
            if (args["orientation"] != null) t.Orientation = JsonHelper.Quat(args["orientation"]);
            if (args["scale"] != null) t.Scale = JsonHelper.Vec3(args["scale"]);
            var parent = args["parent"] != null ? ActorResolver.Resolve(args["parent"]) : null;
            var instance = parent != null
                ? PrefabManager.SpawnPrefab(prefab, parent, t)
                : PrefabManager.SpawnPrefab(prefab, t);
            if (instance == null) throw new McpException("Prefab spawn failed.");
            var name = JsonHelper.Str(args, "name");
            if (!string.IsNullOrEmpty(name)) instance.Name = name;
            if (instance.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(instance.Scene);
            return JsonHelper.ActorJson(instance);
        }

        private static object ApplyPrefab(JObject args)
        {
            var actor = ResolveArg(args);
            bool result = PrefabManager.ApplyAll(actor);
            return new { applied = result };
        }

        private static object BreakPrefabLink(JObject args)
        {
            var actor = ResolveArg(args);
            actor.BreakPrefabLink();
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new { broken = actor.ID.ToString() };
        }
    }
}