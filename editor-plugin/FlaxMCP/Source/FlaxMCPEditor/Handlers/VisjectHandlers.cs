using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using FlaxEditor;
using FlaxEditor.Surface;
using FlaxEditor.Windows;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Visject graph manipulation (materials, particle emitters, animation graphs, visual scripts,
    /// material/emitter functions) through the editor surface of the asset window.
    /// The surface loads asynchronously after the window opens, so every command waits for it.
    /// </summary>
    public static class VisjectHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("visject.inspect", Inspect);
            bridge.Register("visject.parameter_archetype", ParameterArchetype);
            bridge.Register("visject.add_parameter", AddParameter);
            bridge.Register("visject.set_node_value", SetNodeValue);
            bridge.Register("visject.add_node", AddNode);
            bridge.Register("visject.connect", Connect);
            bridge.Register("visject.delete_node", DeleteNode);
            bridge.Register("visject.save", Save);
        }

        private static object RV(object o, string name)
        {
            if (o == null) return null;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                var p = t.GetProperty(name, flags);
                if (p != null) return p.GetValue(o);
                var f = t.GetField(name, flags);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        private static VisjectSurface OpenSurface(JObject args, out Asset asset, out EditorWindow window)
        {
            var token = args["asset"] ?? args["path"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'asset' (path or GUID of a Visject-based asset).");
            asset = JsonHelper.LoadAsset(token, typeof(Asset));
            window = Editor.Instance.ContentEditing.Open(asset, false);
            if (window == null) throw new McpException("Could not open an editor window for the asset.");
            var prop = window.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(p => typeof(VisjectSurface).IsAssignableFrom(p.PropertyType));
            if (prop == null)
                throw new McpException($"Window {window.GetType().Name} does not expose a Visject surface (asset type '{asset.TypeName}' is not graph-based).");
            return (VisjectSurface)prop.GetValue(window);
        }

        /// <summary>
        /// Opens the surface on the main thread, waits (off-thread) for the graph to load,
        /// then runs the operation on the main thread.
        /// </summary>
        private static object WithSurface(JObject args, Func<VisjectSurface, Asset, EditorWindow, object> work)
        {
            var surface = OpenSurface(args, out var asset, out var window);
            return new PendingResult
            {
                Wait = () =>
                {
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 15000)
                    {
                        int count = (int)McpBridge.RunOnMain(() => surface.Nodes.Count);
                        if (count > 0) break;
                        Thread.Sleep(150);
                    }
                    Thread.Sleep(300);
                    return McpBridge.RunOnMain(() => work(surface, asset, window), 30000);
                },
            };
        }

        private static SurfaceNode FindNode(VisjectSurface surface, JToken token)
        {
            if (token == null) throw new McpException("Missing node id.");
            var node = surface.FindNode(token.Value<uint>());
            if (node == null) throw new McpException($"Node {token} not found on the surface.");
            return node;
        }

        private static JObject NodeJson(SurfaceNode n)
        {
            var archetype = RV(n, "Archetype");
            var o = new JObject
            {
                ["id"] = Convert.ToUInt32(RV(n, "ID")),
                ["title"] = n.Title,
                ["x"] = n.X,
                ["y"] = n.Y,
                ["archetype"] = archetype != null ? new JObject
                {
                    ["id"] = Convert.ToUInt16(RV(archetype, "TypeID")),
                    ["group"] = Convert.ToUInt16(RV(RV(n, "GroupArchetype"), "GroupID")),
                    ["name"] = RV(archetype, "Title")?.ToString(),
                } : null,
                ["values"] = JsonHelper.ToJson(RV(n, "Values")),
            };
            var boxes = new JArray();
            for (int i = 0; i < 64; i++)
            {
                if (!n.TryGetBox(i, out var box)) break;
                var b = new JObject
                {
                    ["id"] = box.ID,
                    ["isOutput"] = box.IsOutput,
                    ["type"] = box.CurrentType.TypeName,
                };
                if (RV(box, "Connections") is System.Collections.IEnumerable connections)
                {
                    var conns = new JArray();
                    foreach (var c in connections)
                    {
                        var otherNode = RV(c, "Node");
                        conns.Add(new JObject
                        {
                            ["box"] = Convert.ToInt32(RV(c, "ID")),
                            ["node"] = otherNode != null ? Convert.ToUInt32(RV(otherNode, "ID")) : 0,
                        });
                    }
                    b["connections"] = conns;
                }
                boxes.Add(b);
            }
            o["boxes"] = boxes;
            return o;
        }

        private static object Inspect(JObject args)
        {
            return WithSurface(args, (surface, asset, _) =>
            {
                var nodes = new JArray();
                foreach (var n in surface.Nodes)
                    nodes.Add(NodeJson(n));
                return new JObject
                {
                    ["asset"] = asset.Path,
                    ["typeName"] = asset.TypeName,
                    ["nodes"] = nodes,
                };
            });
        }

        /// <summary>
        /// Returns the group/type ids of the "Get Parameter" node archetype for the surface,
        /// so clients can spawn parameter nodes with visject.add_node.
        /// </summary>
        private static object ParameterArchetype(JObject args)
        {
            return WithSurface(args, (surface, _, _) =>
            {
                var method = surface.GetType().GetMethod("GetParameterGetterNodeArchetype", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (method == null)
                    throw new McpException("This surface type does not support parameter nodes.");
                var invokeArgs = new object[] { (ushort)0 };
                var arch = method.Invoke(surface, invokeArgs);
                // The out parameter is not the archetype TypeID; read it from the archetype itself.
                ushort type = Convert.ToUInt16(RV(arch, "TypeID"));
                int group = -1;
                // The groups list is stored in the (misleadingly named) NodeArchetypes field.
                if (RV(surface, "NodeArchetypes") is System.Collections.IEnumerable groups)
                {
                    foreach (var g in groups)
                    {
                        if (RV(g, "Archetypes") is System.Collections.IEnumerable archetypes)
                        {
                            foreach (var n in archetypes)
                            {
                                if (ReferenceEquals(n, arch))
                                {
                                    group = Convert.ToInt32(RV(g, "GroupID"));
                                    break;
                                }
                            }
                        }
                        if (group >= 0) break;
                    }
                }
                if (group < 0)
                    throw new McpException("Could not resolve the parameter group archetype.");
                return new { group, type, name = RV(arch, "Title")?.ToString() };
            });
        }

        private static int FindGroup(VisjectSurface surface, object arch)
        {
            if (RV(surface, "NodeArchetypes") is System.Collections.IEnumerable groups)
            {
                foreach (var g in groups)
                {
                    if (RV(g, "Archetypes") is System.Collections.IEnumerable archetypes)
                    {
                        foreach (var n in archetypes)
                        {
                            if (ReferenceEquals(n, arch))
                                return Convert.ToInt32(RV(g, "GroupID"));
                        }
                    }
                }
            }
            return -1;
        }

        private static Type ParameterClrType(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "float": case "single": return typeof(float);
                case "bool": case "boolean": return typeof(bool);
                case "int": case "integer": return typeof(int);
                case "vector2": return typeof(Vector2);
                case "vector3": return typeof(Vector3);
                case "vector4": return typeof(Vector4);
                case "color": return typeof(Color);
                case "texture": return typeof(Texture);
                case "cubetexture": return typeof(CubeTexture);
                default: return TypeCache.FindAnyType(name) ?? TypeCache.FindAnyType("FlaxEngine." + name);
            }
        }

        /// <summary>
        /// Creates a surface parameter (like the editor's "New Parameter") and spawns its getter node.
        /// </summary>
        private static object AddParameter(JObject args)
        {
            return WithSurface(args, (surface, _, _) =>
            {
                var name = JsonHelper.Str(args, "name");
                if (string.IsNullOrEmpty(name)) throw new McpException("Missing parameter 'name'.");
                var clrType = ParameterClrType(JsonHelper.Str(args, "type", "Float"));
                if (clrType == null) throw new McpException("Unknown parameter type (Float, Bool, Int, Vector2/3/4, Color, Texture, CubeTexture or a type name).");
                var param = (SurfaceParameter)Activator.CreateInstance(typeof(SurfaceParameter));
                param.Type = new FlaxEditor.Scripting.ScriptType(clrType);
                param.ID = Guid.NewGuid();
                param.Name = name;
                param.IsPublic = JsonHelper.Bool(args, "isPublic", true);
                param.Value = args["value"] != null ? JsonHelper.FromJson(args["value"], clrType) : (clrType.IsValueType ? Activator.CreateInstance(clrType) : null);
                surface.Parameters.Add(param);

                var method = surface.GetType().GetMethod("GetParameterGetterNodeArchetype", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (method == null) throw new McpException("This surface type does not support parameter nodes.");
                var invokeArgs = new object[] { (ushort)0 };
                var arch = method.Invoke(surface, invokeArgs);
                ushort type = Convert.ToUInt16(RV(arch, "TypeID"));
                int group = FindGroup(surface, arch);
                if (group < 0) throw new McpException("Could not resolve the parameter group archetype.");
                SurfaceNode spawned = null;
                var position = new Float2(JsonHelper.Float(args, "x", -300), JsonHelper.Float(args, "y"));
                surface.Context.SpawnNode((ushort)group, type, position, new object[] { param.ID }, n => spawned = n);
                spawned?.UpdateBoxesTypes();
                surface.Context.MarkAsModified(true);
                return new JObject
                {
                    ["parameterId"] = param.ID.ToString(),
                    ["name"] = name,
                    ["node"] = spawned != null ? NodeJson(spawned) : null,
                };
            });
        }

        private static object SetNodeValue(JObject args)
        {
            return WithSurface(args, (surface, _, _) =>
            {
                var node = FindNode(surface, args["node"]);
                int index = JsonHelper.Int(args, "index");
                var values = RV(node, "Values") as object[];
                if (values == null || index < 0 || index >= values.Length)
                    throw new McpException($"Value index {index} out of range (node has {values?.Length ?? 0} values).");
                var current = values[index];
                var converted = current != null
                    ? JsonHelper.FromJson(args["value"], current.GetType())
                    : args["value"]?.ToObject<object>();
                node.SetValue(index, converted, true);
                surface.Context.MarkAsModified(true);
                var after = RV(node, "Values") as object[];
                return new JObject
                {
                    ["node"] = Convert.ToUInt32(RV(node, "ID")),
                    ["index"] = index,
                    ["value"] = JsonHelper.ToJson(after != null && index < after.Length ? after[index] : converted),
                };
            });
        }

        private static object AddNode(JObject args)
        {
            return WithSurface(args, (surface, _, _) =>
            {
                ushort group = (ushort)JsonHelper.Int(args, "group");
                ushort type = (ushort)JsonHelper.Int(args, "type");
                var position = new Float2(JsonHelper.Float(args, "x"), JsonHelper.Float(args, "y"));
                object[] values = null;
                if (args["values"] is JArray va)
                {
                    // Convert JSON values to the archetype's CLR value types (e.g. Guid, not string).
                    object[] defaults = null;
                    if (RV(surface, "NodeArchetypes") is System.Collections.IEnumerable groups)
                    {
                        foreach (var g in groups)
                        {
                            if (Convert.ToInt32(RV(g, "GroupID")) != group) continue;
                            if (RV(g, "Archetypes") is System.Collections.IEnumerable archetypes)
                            {
                                foreach (var a in archetypes)
                                {
                                    if (Convert.ToInt32(RV(a, "TypeID")) == type)
                                    {
                                        defaults = RV(a, "DefaultValues") as object[];
                                        break;
                                    }
                                }
                            }
                            break;
                        }
                    }
                    values = new object[va.Count];
                    for (int i = 0; i < va.Count; i++)
                    {
                        var targetType = defaults != null && i < defaults.Length && defaults[i] != null
                            ? defaults[i].GetType()
                            : typeof(object);
                        values[i] = JsonHelper.FromJson(va[i], targetType);
                    }
                }
                SurfaceNode spawned = null;
                surface.Context.SpawnNode(group, type, position, values, n => spawned = n);
                if (spawned == null && values != null)
                {
                    // Value layouts differ per archetype; retry with archetype defaults.
                    surface.Context.SpawnNode(group, type, position, null, n => spawned = n);
                }
                if (spawned == null)
                    throw new McpException($"SpawnNode failed for group={group} type={type}. Use visject.inspect on an existing graph to discover archetype ids.");
                surface.Context.MarkAsModified(true);
                return NodeJson(spawned);
            });
        }

        private static object Connect(JObject args)
        {
            return WithSurface(args, (surface, _, _) =>
            {
                var from = FindNode(surface, args["fromNode"]);
                var to = FindNode(surface, args["toNode"]);
                int fromBox = JsonHelper.Int(args, "fromBox");
                int toBox = JsonHelper.Int(args, "toBox");
                if (!from.TryGetBox(fromBox, out var b1) || !to.TryGetBox(toBox, out var b2))
                    throw new McpException("Box index not found on one of the nodes (see visject.inspect).");
                try
                {
                    b1.Connect(b2);
                }
                catch
                {
                    b2.Connect(b1);
                }
                surface.Context.MarkAsModified(true);
                return new { connected = true };
            });
        }

        private static object DeleteNode(JObject args)
        {
            return WithSurface(args, (surface, _, _) =>
            {
                var node = FindNode(surface, args["node"]);
                surface.Delete(node, true);
                surface.Context.MarkAsModified(true);
                return new { deleted = true };
            });
        }

        private static object Save(JObject args)
        {
            return WithSurface(args, (surface, asset, window) =>
            {
                var save = window.GetType().GetMethod("Save", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (save != null)
                {
                    save.Invoke(window, null);
                    return new { saved = asset.Path, via = "window" };
                }
                if (!surface.Save())
                    throw new McpException("Surface save failed.");
                return new { saved = asset.Path, via = "surface" };
            });
        }
    }
}