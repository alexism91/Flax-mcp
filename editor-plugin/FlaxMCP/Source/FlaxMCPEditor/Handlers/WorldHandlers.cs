using System;
using System.Linq;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Deep world subsystems: particles parameters/bursts, terrain patches/heightmaps,
    /// foliage types, UI control trees, navigation info, scene info and extra physics casts.
    /// </summary>
    public static class WorldHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("particles.get_parameters", ParticlesParameters);
            bridge.Register("particles.get_info", ParticlesInfo);
            bridge.Register("particles.spawn", ParticlesSpawn);
            bridge.Register("terrain.get_info", TerrainInfo);
            bridge.Register("terrain.setup", TerrainSetup);
            bridge.Register("terrain.set_heightmap", TerrainHeightmap);
            bridge.Register("foliage.get_info", FoliageInfo);
            bridge.Register("foliage.add_type", FoliageAddType);
            bridge.Register("foliage.clear", FoliageClear);
            bridge.Register("ui.get_tree", UiTree);
            bridge.Register("nav.get_info", NavInfo);
            bridge.Register("scene.get_info", SceneInfo);
            bridge.Register("physics.sphere_cast", SphereCast);
            bridge.Register("physics.box_cast", BoxCast);
            bridge.Register("physics.line_cast", LineCast);
            bridge.Register("physics.overlap_box", OverlapBox);
        }

        private static Actor ResolveActor(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            return ActorResolver.Resolve(token);
        }

        // ---- Particles ----

        private static ParticleEffect ResolveEffect(JObject args)
        {
            var actor = ResolveActor(args);
            var effect = actor as ParticleEffect ?? actor.GetChild<ParticleEffect>();
            if (effect == null) throw new McpException($"Actor '{actor.Name}' has no ParticleEffect.");
            return effect;
        }

        private static object ParticlesParameters(JObject args)
        {
            return new JObject { ["parameters"] = JsonHelper.ToJson(ResolveEffect(args).Parameters) };
        }

        private static object ParticlesInfo(JObject args)
        {
            var e = ResolveEffect(args);
            return new JObject
            {
                ["isPlaying"] = e.IsPlaying,
                ["isLooping"] = e.IsLooping,
                ["particlesCount"] = e.ParticlesCount,
                ["simulationSpeed"] = e.SimulationSpeed,
                ["updateMode"] = e.UpdateMode.ToString(),
                ["particleSystem"] = e.ParticleSystem != null ? e.ParticleSystem.Path : null,
            };
        }

        private static object ParticlesSpawn(JObject args)
        {
            var e = ResolveEffect(args);
            e.SpawnParticles(JsonHelper.Int(args, "count", 10), JsonHelper.Str(args, "track"));
            return new { spawned = JsonHelper.Int(args, "count", 10) };
        }

        // ---- Terrain ----

        private static Terrain ResolveTerrain(JObject args)
        {
            var actor = ResolveActor(args);
            var terrain = actor as Terrain ?? actor.GetChild<Terrain>();
            if (terrain == null) throw new McpException($"Actor '{actor.Name}' has no Terrain.");
            return terrain;
        }

        private static object TerrainInfo(JObject args)
        {
            var t = ResolveTerrain(args);
            return new JObject
            {
                ["patchSize"] = t.PatchSize,
                ["chunkSize"] = t.ChunkSize,
                ["heightmapSize"] = t.HeightmapSize,
                ["lodCount"] = t.LODCount,
                ["patchesCount"] = t.PatchesCount,
                ["material"] = t.Material != null ? t.Material.Path : null,
                ["boundsExtent"] = JsonHelper.ToJson(t.BoundsExtent),
            };
        }

        private static object TerrainSetup(JObject args)
        {
            var t = ResolveTerrain(args);
            int lodCount = JsonHelper.Int(args, "lodCount", 4);
            int chunkSize = JsonHelper.Int(args, "chunkSize", 63);
            t.Setup(lodCount, chunkSize);
            var patches = new Int2(JsonHelper.Int(args, "patchesX", 1), JsonHelper.Int(args, "patchesZ", 1));
            t.AddPatches(ref patches);
            return new JObject { ["lodCount"] = t.LODCount, ["chunkSize"] = t.ChunkSize, ["patchesCount"] = t.PatchesCount };
        }

        private static object TerrainHeightmap(JObject args)
        {
            var t = ResolveTerrain(args);
            var coord = new Int2(JsonHelper.Int(args, "patchX"), JsonHelper.Int(args, "patchZ"));
            var heights = (args["heights"] as JArray ?? throw new McpException("Missing 'heights' array.")).Select(h => h.Value<float>()).ToArray();
            byte[] holes = null;
            if (args["holes"] is JArray ha)
                holes = ha.Select(h => h.Value<byte>()).ToArray();
            t.SetupPatchHeightMap(ref coord, heights, holes, JsonHelper.Bool(args, "forceVirtualStorage"));
            return new { updated = true, patchX = coord.X, patchZ = coord.Y, samples = heights.Length };
        }

        // ---- Foliage ----

        private static Foliage ResolveFoliage(JObject args)
        {
            var actor = ResolveActor(args);
            var foliage = actor as Foliage ?? actor.GetChild<Foliage>();
            if (foliage == null) throw new McpException($"Actor '{actor.Name}' has no Foliage.");
            return foliage;
        }

        private static object FoliageInfo(JObject args)
        {
            var f = ResolveFoliage(args);
            return new JObject
            {
                ["foliageTypesCount"] = f.FoliageTypesCount,
                ["instancesCount"] = f.InstancesCount,
                ["globalDensityScale"] = Foliage.GlobalDensityScale,
                ["types"] = JsonHelper.ToJson(f.FoliageTypes),
            };
        }

        private static object FoliageAddType(JObject args)
        {
            var f = ResolveFoliage(args);
            var modelToken = args["model"];
            if (modelToken == null) throw new McpException("Missing 'model' (Model asset path or GUID).");
            var model = JsonHelper.LoadAsset(modelToken, typeof(Model)) as Model;
            f.AddFoliageType(model);
            return new { foliageTypesCount = f.FoliageTypesCount };
        }

        private static object FoliageClear(JObject args)
        {
            var f = ResolveFoliage(args);
            f.RemoveAllInstances();
            return new { instancesCount = f.InstancesCount };
        }

        // ---- UI ----

        private static object UiTree(JObject args)
        {
            var actor = ResolveActor(args);
            var canvas = actor as UICanvas ?? actor.GetChild<UICanvas>();
            if (canvas == null) throw new McpException($"Actor '{actor.Name}' has no UICanvas.");
            int depth = JsonHelper.Int(args, "depth", 6);

            JObject ControlJson(FlaxEngine.GUI.Control c, string path, int d)
            {
                var o = new JObject
                {
                    ["path"] = path,
                    ["type"] = c.GetType().Name,
                    ["visible"] = c.Visible,
                    ["enabled"] = c.Enabled,
                    ["bounds"] = new JObject { ["x"] = c.X, ["y"] = c.Y, ["width"] = c.Width, ["height"] = c.Height },
                };
                var childrenProp = c.GetType().GetProperty("Children");
                if (d > 0 && childrenProp != null && childrenProp.GetValue(c) is System.Collections.IEnumerable children)
                {
                    var arr = new JArray();
                    int i = 0;
                    foreach (var child in children)
                    {
                        if (child is FlaxEngine.GUI.Control cc)
                            arr.Add(ControlJson(cc, path + "/" + i, d - 1));
                        i++;
                    }
                    o["children"] = arr;
                }
                return o;
            }

            return ControlJson(canvas.GUI, "0", depth);
        }

        // ---- Navigation ----

        private static object NavInfo(JObject args)
        {
            var actor = ResolveActor(args);
            var nav = actor as NavMesh ?? actor.GetChild<NavMesh>();
            if (nav == null) throw new McpException($"Actor '{actor.Name}' has no NavMesh.");
            return new JObject
            {
                ["properties"] = JsonHelper.ToJson(nav.Properties),
                ["showDebugDraw"] = nav.ShowDebugDraw,
            };
        }

        // ---- Scene ----

        private static object SceneInfo(JObject args)
        {
            var s = JsonHelper.Str(args, "id") ?? JsonHelper.Str(args, "name") ?? JsonHelper.Str(args, "path");
            var scene = string.IsNullOrEmpty(s) ? Level.Scenes.FirstOrDefault() : ActorResolver.ResolveScene(s);
            if (scene == null) throw new McpException("No scene loaded.");
            return new JObject
            {
                ["id"] = scene.ID.ToString(),
                ["name"] = scene.Name,
                ["path"] = scene.Path,
                ["lightmapSettings"] = JsonHelper.ToJson(scene.LightmapSettings),
                ["bounds"] = JsonHelper.ToJson(scene.BoundingBoxWithChildren),
            };
        }

        // ---- Physics casts ----

        private static JObject HitJson(bool hit, RayCastHit h)
        {
            return new JObject
            {
                ["hit"] = hit,
                ["point"] = JsonHelper.ToJson(h.Point),
                ["normal"] = JsonHelper.ToJson(h.Normal),
                ["distance"] = h.Distance,
                ["collider"] = h.Collider != null ? JsonHelper.ActorJson(h.Collider) : null,
            };
        }

        private static object SphereCast(JObject args)
        {
            var center = JsonHelper.Vec3(args["center"]);
            float radius = JsonHelper.Float(args, "radius", 50);
            var direction = JsonHelper.Vec3(args["direction"]);
            float maxDistance = JsonHelper.Float(args, "maxDistance", 10000);
            uint mask = args["layerMask"]?.Value<uint>() ?? uint.MaxValue;
            bool triggers = JsonHelper.Bool(args, "hitTriggers", true);
            bool hit = Physics.SphereCast(center, radius, direction, out var h, maxDistance, mask, triggers);
            return HitJson(hit, h);
        }

        private static object BoxCast(JObject args)
        {
            var center = JsonHelper.Vec3(args["center"]);
            var half = JsonHelper.Vec3(args["halfExtents"]);
            var direction = JsonHelper.Vec3(args["direction"]);
            var rotation = args["rotation"] != null ? JsonHelper.Euler(args["rotation"]) : Quaternion.Identity;
            float maxDistance = JsonHelper.Float(args, "maxDistance", 10000);
            uint mask = args["layerMask"]?.Value<uint>() ?? uint.MaxValue;
            bool triggers = JsonHelper.Bool(args, "hitTriggers", true);
            bool hit = Physics.BoxCast(center, half, direction, out var h, rotation, maxDistance, mask, triggers);
            return HitJson(hit, h);
        }

        private static object LineCast(JObject args)
        {
            var start = JsonHelper.Vec3(args["start"]);
            var end = JsonHelper.Vec3(args["end"]);
            uint mask = args["layerMask"]?.Value<uint>() ?? uint.MaxValue;
            bool triggers = JsonHelper.Bool(args, "hitTriggers", true);
            bool hit = Physics.LineCast(start, end, out var h, mask, triggers);
            return HitJson(hit, h);
        }

        private static object OverlapBox(JObject args)
        {
            var center = JsonHelper.Vec3(args["center"]);
            var half = JsonHelper.Vec3(args["halfExtents"]);
            var rotation = args["rotation"] != null ? JsonHelper.Euler(args["rotation"]) : Quaternion.Identity;
            uint mask = args["layerMask"]?.Value<uint>() ?? uint.MaxValue;
            bool triggers = JsonHelper.Bool(args, "hitTriggers", true);
            Physics.OverlapBox(center, half, out Collider[] results, rotation, mask, triggers);
            var arr = new JArray();
            if (results != null)
                foreach (var c in results)
                    arr.Add(JsonHelper.ActorJson(c));
            return new JObject { ["colliders"] = arr, ["count"] = arr.Count };
        }
    }
}