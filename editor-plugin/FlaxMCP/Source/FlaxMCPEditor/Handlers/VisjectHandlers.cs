using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using FlaxEditor;
using FlaxEditor.Scripting;
using FlaxEditor.Surface;
using FlaxEditor.Surface.Elements;
using FlaxEditor.Windows;
using FlaxEditor.Windows.Assets;
using FlaxEngine;
using FlaxEngine.Utilities;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Visject graph manipulation (materials, particle emitters, animation graphs, visual scripts, behavior trees,
    /// material/emitter/animation functions) through the editor surface of the asset window.
    /// The surface loads asynchronously after the window opens, so every command waits for it.
    /// </summary>
    public static class VisjectHandlers
    {
        private const int LoadTimeoutMs = 15000;

        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("visject.inspect", args => WithSurface(args, false, Inspect));
            bridge.Register("visject.list_nodes", args => WithSurface(args, false, ListNodes));
            bridge.Register("visject.parameter_archetype", args => WithSurface(args, false, ParameterArchetype));
            bridge.Register("visject.add_parameter", args => WithSurface(args, true, AddParameter));
            bridge.Register("visject.set_node_value", args => WithSurface(args, true, SetNodeValue));
            bridge.Register("visject.add_node", args => WithSurface(args, true, AddNode));
            bridge.Register("visject.connect", args => WithSurface(args, true, Connect));
            bridge.Register("visject.disconnect", args => WithSurface(args, true, Disconnect));
            bridge.Register("visject.delete_node", args => WithSurface(args, true, DeleteNode));
            bridge.Register("visject.save", Save);
        }

        // ---- opening the graph ----

        /// <summary>Reads a public or private member, searching the base classes too (many editor members are not public).</summary>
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

        private static bool IsLoaded(EditorWindow window, VisjectSurface surface)
        {
            if (window.IsDisposing || surface.IsDisposing)
                throw new McpException("The asset window was closed while its graph was loading (see the editor log).");
            if (surface.RootContext == null) return false;
            // Every graph window raises this flag until the graph is loaded. An empty graph is valid, so counting nodes is only a fallback.
            if (RV(window, "_isWaitingForSurfaceLoad") is bool waiting) return !waiting;
            return surface.Nodes.Count > 0;
        }

        /// <summary>
        /// Opens the asset window on the main thread, waits (off-thread) for the graph to load,
        /// then runs the operation on the main thread.
        /// </summary>
        private static PendingResult WhenLoaded(JObject args, Func<VisjectSurface, Asset, EditorWindow, object> work)
        {
            var surface = OpenSurface(args, out var asset, out var window);
            return new PendingResult
            {
                Wait = () =>
                {
                    var sw = Stopwatch.StartNew();
                    while (!(bool)McpBridge.RunOnMain(() => IsLoaded(window, surface)))
                    {
                        if (sw.ElapsedMilliseconds > LoadTimeoutMs)
                            throw new McpException($"The graph of '{asset.Path}' did not load within {LoadTimeoutMs / 1000} seconds.");
                        Thread.Sleep(50);
                    }
                    return McpBridge.RunOnMain(() => work(surface, asset, window), 30000);
                },
            };
        }

        /// <summary>Runs an operation in the graph selected by the optional 'graph' argument (the root graph by default).</summary>
        private static object WithSurface(JObject args, bool edit, Func<VisjectSurface, JObject, JObject> work)
        {
            return WhenLoaded(args, (surface, asset, window) =>
            {
                if (edit && !surface.CanEdit)
                    throw new McpException("The graph is read-only right now (stop the play mode first).");
                var result = InGraph(surface, args, work);
                if (work == AddParameter)
                    (window as IVisjectSurfaceWindow)?.OnParamAddUndo(); // Refreshes the parameters panel
                result["asset"] = asset.Path;
                return result;
            });
        }

        private static JObject InGraph(VisjectSurface surface, JObject args, Func<VisjectSurface, JObject, JObject> work)
        {
            // Keep the graph the user was looking at.
            var shown = surface.ContextStack.Reverse().Select(c => c.Context).ToList();
            OpenGraph(surface, args["graph"]);
            try
            {
                return work(surface, args);
            }
            finally
            {
                if (surface.Context.Context != shown[shown.Count - 1])
                {
                    surface.OpenContext(surface.RootContext.Context);
                    try
                    {
                        foreach (var context in shown.Skip(1))
                            surface.OpenContext(context);
                    }
                    catch (Exception)
                    {
                        // That sub-graph no longer exists: stay on the root graph.
                        surface.OpenContext(surface.RootContext.Context);
                    }
                }
            }
        }

        /// <summary>
        /// Opens a nested graph: a list of steps from the root, each one being a node id (state machine, state)
        /// or "source>destination" (rule graph of a state transition).
        /// </summary>
        private static void OpenGraph(VisjectSurface surface, JToken path)
        {
            surface.OpenContext(surface.RootContext.Context);
            if (path == null || path.Type == JTokenType.Null) return;
            var steps = path is JArray array
                ? array.Select(s => s.Value<string>())
                : path.Value<string>().Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var step in steps)
            {
                object target;
                var arrow = step.IndexOf('>');
                if (arrow >= 0)
                {
                    var source = FindNode(surface, step.Substring(0, arrow), "graph");
                    var destination = FindNode(surface, step.Substring(arrow + 1), "graph");
                    target = FindTransition(source, destination) ?? throw new McpException($"No transition from state {source.ID} to state {destination.ID}.");
                }
                else
                {
                    target = FindNode(surface, step, "graph");
                }
                if (!(target is ISurfaceContext context))
                    throw new McpException($"{Label((SurfaceNode)target)} has no nested graph.");
                surface.OpenContext(context);
            }
        }

        // ---- lookups ----

        private static SurfaceNode FindNode(VisjectSurface surface, JToken token, string argument)
        {
            if (token == null || token.Type == JTokenType.Null) throw new McpException($"Missing '{argument}' (node id).");
            if (!uint.TryParse(token.ToString().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                throw new McpException($"'{token}' is not a node id ({argument}).");
            var node = surface.FindNode(id);
            if (node == null)
                throw new McpException($"Node {id} not found in this graph. Nodes: {string.Join(", ", surface.Nodes.Take(30).Select(Label))}.");
            return node;
        }

        private static string Label(SurfaceNode node) => $"{node.ID} '{node.Title}'";

        private static string Label(Box box) => string.IsNullOrEmpty(box.Text) ? $"box {box.ID}" : $"box {box.ID} '{box.Text}'";

        private static string TypeName(VisjectSurface surface, Box box) => VisjectCatalog.TypeName(surface, box.CurrentType, box.ParentNode.Archetype.ConnectionsHints);

        private static string ListBoxes(VisjectSurface surface, IEnumerable<Box> boxes)
        {
            var text = string.Join(", ", boxes.Select(b => $"{Label(b)} ({TypeName(surface, b) ?? "any"})"));
            return text.Length == 0 ? "none" : text;
        }

        /// <summary>All the boxes of a node. Ids may have gaps (e.g. Normal Map), so they cannot be enumerated by counting.</summary>
        private static List<Box> Boxes(SurfaceNode node) => node.Elements.OfType<Box>().ToList();

        /// <summary>Boxes selected by id or by name (every box when the argument is omitted).</summary>
        private static List<Box> MatchBoxes(SurfaceNode node, JToken token)
        {
            var boxes = Boxes(node);
            if (token == null || token.Type == JTokenType.Null) return boxes;
            var text = token.ToString();
            var key = VisjectCatalog.Normalize(text);
            var result = token.Type == JTokenType.String ? boxes.Where(b => key.Length > 0 && VisjectCatalog.Normalize(b.Text) == key).ToList() : new List<Box>();
            if (result.Count == 0 && int.TryParse(text, out var id))
                result = boxes.Where(b => b.ID == id).ToList();
            if (result.Count == 0)
                throw new McpException($"Node {Label(node)} has no box '{text}'. Inputs: {ListBoxes(node.Surface, boxes.Where(b => !b.IsOutput))}. Outputs: {ListBoxes(node.Surface, boxes.Where(b => b.IsOutput))}.");
            return result;
        }

        private struct Link : IEquatable<Link>
        {
            public Box Output, Input;
            public bool Equals(Link other) => Output == other.Output && Input == other.Input;
            public override bool Equals(object obj) => obj is Link other && Equals(other);
            public override int GetHashCode() => (Output, Input).GetHashCode();

            public JObject ToJson() => new JObject
            {
                ["fromNode"] = Output.ParentNode.ID,
                ["fromBox"] = Output.ID,
                ["toNode"] = Input.ParentNode.ID,
                ["toBox"] = Input.ID,
            };
        }

        private static List<Link> Links(IEnumerable<SurfaceNode> nodes)
        {
            return nodes.SelectMany(Boxes).Where(b => b.IsOutput).SelectMany(b => b.Connections.Select(c => new Link { Output = b, Input = c })).ToList();
        }

        /// <summary>Runs an edit and returns the links it removed as a side effect (single-link boxes, type changes).</summary>
        private static JArray RemovedLinks(VisjectSurface surface, Action edit)
        {
            var before = Links(surface.Nodes);
            edit();
            return new JArray(before.Except(Links(surface.Nodes)).Select(l => l.ToJson()));
        }

        // ---- animation state machines: states are linked by transitions, not by boxes ----

        private static bool IsState(SurfaceNode node) => node is IConnectionInstigator && node.GroupArchetype.GroupID == 9;

        private static IEnumerable<object> Transitions(SurfaceNode state) => (RV(state, "Transitions") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();

        private static SurfaceNode Destination(object transition) => (SurfaceNode)RV(transition, "DestinationState");

        private static object FindTransition(SurfaceNode source, SurfaceNode destination) => Transitions(source).FirstOrDefault(t => Destination(t) == destination);

        private static readonly string[] TransitionSettings = { "Enabled", "Solo", "UseDefaultRule", "Order", "BlendDuration", "BlendMode", "Interruption" };

        private static JObject TransitionJson(SurfaceNode source, object transition)
        {
            var destination = Destination(transition);
            var o = new JObject { ["toNode"] = destination.ID, ["ruleGraph"] = $"{source.ID}>{destination.ID}" };
            foreach (var setting in TransitionSettings)
                o[char.ToLowerInvariant(setting[0]) + setting.Substring(1)] = JsonHelper.ToJson(RV(transition, setting));
            return o;
        }

        private static void ApplyTransitionSettings(SurfaceNode source, SurfaceNode destination, JToken settings)
        {
            if (settings == null || settings.Type == JTokenType.Null) return;
            var values = settings as JObject ?? throw new McpException("'transition' must be an object.");
            foreach (var pair in values.Properties())
            {
                var name = TransitionSettings.FirstOrDefault(s => string.Equals(s, pair.Name, StringComparison.OrdinalIgnoreCase))
                           ?? throw new McpException($"Unknown transition setting '{pair.Name}'. Available: {string.Join(", ", TransitionSettings)}.");
                // Saving a setting may rebuild the transition objects, so look it up each time.
                var transition = FindTransition(source, destination);
                var property = transition.GetType().GetProperty(name);
                property.SetValue(transition, JsonHelper.FromJson(pair.Value, property.PropertyType));
            }
        }

        // ---- inspect ----

        private static JObject NodeJson(VisjectSurface surface, SurfaceNode n)
        {
            var o = new JObject
            {
                ["id"] = n.ID,
                ["title"] = n.Title,
                ["x"] = n.X,
                ["y"] = n.Y,
                ["archetype"] = new JObject
                {
                    ["group"] = n.GroupArchetype.GroupID,
                    ["type"] = n.Archetype.TypeID,
                    ["id"] = n.Archetype.TypeID,
                    ["name"] = n.Archetype.Title,
                },
                ["values"] = ValuesJson(n),
            };
            var boxes = new JArray();
            foreach (var box in Boxes(n))
            {
                var b = new JObject
                {
                    ["id"] = box.ID,
                    ["name"] = box.Text,
                    ["isOutput"] = box.IsOutput,
                    ["type"] = TypeName(surface, box),
                };
                if (!box.IsOutput && box.Archetype.ValueIndex >= 0 && n.Values != null && box.Archetype.ValueIndex < n.Values.Length)
                    b["valueIndex"] = box.Archetype.ValueIndex;
                if (box.IsDisabled) b["disabled"] = true;
                b["connections"] = new JArray(box.Connections.Select(c => new JObject { ["node"] = c.ParentNode.ID, ["box"] = c.ID, ["boxName"] = c.Text }));
                boxes.Add(b);
            }
            o["boxes"] = boxes;
            if (n is ISurfaceContext) o["hasNestedGraph"] = true;
            if (IsState(n))
            {
                if (RV(n, "FirstState") is SurfaceNode first) o["firstState"] = first.ID;
                o["transitions"] = new JArray(Transitions(n).Select(t => TransitionJson(n, t)));
            }
            if (RV(n, "DecoratorIds") is List<uint> decorators && decorators.Count > 0) o["decorators"] = new JArray(decorators);
            return o;
        }

        private static JArray ValuesJson(SurfaceNode node)
        {
            var values = (node.Values ?? Array.Empty<object>()).ToList();
            // Nodes with a variable number of inputs reserve empty slots at the end.
            while (values.Count > 0 && values[values.Count - 1] == null) values.RemoveAt(values.Count - 1);
            return new JArray(values.Select(VisjectCatalog.ValueToJson));
        }

        private static JObject Inspect(VisjectSurface surface, JObject args)
        {
            var nodes = surface.Nodes.AsEnumerable();
            if (args["node"] != null && args["node"].Type != JTokenType.Null)
                nodes = new[] { FindNode(surface, args["node"], "node") };
            return new JObject
            {
                ["graphType"] = surface.GetType().Name.Replace("Surface", string.Empty),
                ["nodes"] = new JArray(nodes.Select(n => NodeJson(surface, n))),
                ["parameters"] = new JArray(surface.Parameters.Select(p => new JObject
                {
                    ["id"] = p.ID.ToString(),
                    ["name"] = p.Name,
                    ["type"] = p.Type.ToString(),
                    ["isPublic"] = p.IsPublic,
                    ["value"] = VisjectCatalog.ValueToJson(p.Value),
                })),
            };
        }

        private static JObject ListNodes(VisjectSurface surface, JObject args)
        {
            var search = JsonHelper.Str(args, "search");
            var category = JsonHelper.Str(args, "category");
            IEnumerable<VisjectCatalog.Entry> entries = VisjectCatalog.Build(surface);
            var categories = entries.GroupBy(e => e.Category).ToDictionary(g => g.Key, g => g.Count());
            if (!string.IsNullOrEmpty(category))
            {
                var key = VisjectCatalog.Normalize(category);
                entries = entries.Where(e => VisjectCatalog.Normalize(e.Category) == key || VisjectCatalog.Normalize(e.Group.Name) == key || e.Group.GroupID.ToString() == category);
            }
            var found = VisjectCatalog.Search(entries, search).ToList();
            // Without a search this is an overview: names and ids only.
            bool details = JsonHelper.Bool(args, "details", !string.IsNullOrWhiteSpace(search));
            int limit = Math.Max(1, JsonHelper.Int(args, "limit", details ? 20 : 500));
            return new JObject
            {
                ["count"] = found.Count,
                ["returned"] = Math.Min(found.Count, limit),
                ["categories"] = JObject.FromObject(categories),
                ["nodes"] = new JArray(found.Take(limit).Select(e => VisjectCatalog.Describe(surface, e, details))),
            };
        }

        // ---- parameters ----

        private static void ParameterGetter(VisjectSurface surface, out GroupArchetype group, out NodeArchetype node)
        {
            var method = typeof(VisjectSurface).GetMethod("GetParameterGetterNodeArchetype", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var invokeArgs = new object[] { (ushort)0 };
            var archetype = surface is BehaviorTreeSurface ? null : method?.Invoke(surface, invokeArgs) as NodeArchetype;
            if (archetype == null || !VisjectCatalog.FindArchetype(surface, (ushort)invokeArgs[0], archetype.TypeID, out group, out node))
                throw new McpException("This graph type does not support parameters.");
        }

        /// <summary>Returns the group/type ids of the "Get Parameter" node of this graph type.</summary>
        private static JObject ParameterArchetype(VisjectSurface surface, JObject args)
        {
            ParameterGetter(surface, out var group, out var node);
            return new JObject { ["group"] = group.GroupID, ["type"] = node.TypeID, ["name"] = node.Title };
        }

        private static Type ParameterClrType(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "float": case "single": return typeof(float);
                case "bool": case "boolean": return typeof(bool);
                case "int": case "integer": return typeof(int);
                case "string": return typeof(string);
                case "float2": return typeof(Float2);
                case "float3": return typeof(Float3);
                case "float4": return typeof(Float4);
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
        private static JObject AddParameter(VisjectSurface surface, JObject args)
        {
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing parameter 'name'.");
            if (surface.GetParameter(name) != null) throw new McpException($"A parameter named '{name}' already exists in this graph.");
            ParameterGetter(surface, out var group, out var archetype);
            var typeName = JsonHelper.Str(args, "type", "Float");
            var type = ParameterClrType(typeName);
            var allowed = (surface.Owner as IVisjectSurfaceWindow)?.NewParameterTypes?.Select(t => t.Type).Where(t => t != null).ToList();
            if (type == null || allowed != null && !allowed.Contains(type))
                throw new McpException($"Parameter type '{typeName}' is not available in this graph." + (allowed != null && allowed.Count < 40 ? $" Available: {string.Join(", ", allowed.Select(t => t.Name))}." : string.Empty));

            var scriptType = new ScriptType(type);
            var param = new SurfaceParameter
            {
                Type = scriptType,
                ID = Guid.NewGuid(),
                Name = name,
                IsPublic = JsonHelper.Bool(args, "isPublic", true),
                Value = args["value"] != null ? JsonHelper.FromJson(args["value"], type) : TypeUtils.GetDefaultValue(scriptType),
            };
            surface.Parameters.Add(param);
            surface.OnParamCreated(param);

            var result = new JObject { ["parameterId"] = param.ID.ToString(), ["name"] = name, ["type"] = param.Type.ToString() };
            if (!VisjectCatalog.IsStateMachineGraph(surface))
                result["node"] = NodeJson(surface, Spawn(surface, args, group, archetype, new object[] { param.ID }));
            return result;
        }

        // ---- values ----

        /// <summary>Converts a JSON value to the type stored by the node.</summary>
        private static object ConvertValue(VisjectSurface surface, GroupArchetype group, JToken token, Type type)
        {
            if (token == null || token.Type == JTokenType.Null)
                return type != null && type.IsValueType ? Activator.CreateInstance(type) : null;
            try
            {
                if (type == null || type == typeof(object))
                {
                    // No type information: use the types the engine works with (not Int64/Double).
                    switch (token.Type)
                    {
                        case JTokenType.Integer: return token.Value<int>();
                        case JTokenType.Float: return token.Value<float>();
                        case JTokenType.Boolean: return token.Value<bool>();
                        case JTokenType.String: return token.Value<string>();
                        case JTokenType.Array when token.Count() == 2: return JsonHelper.FromJson<Float2>(token);
                        case JTokenType.Array when token.Count() == 3: return JsonHelper.FromJson<Float3>(token);
                        case JTokenType.Array when token.Count() == 4: return JsonHelper.FromJson<Float4>(token);
                        default: throw new McpException($"Cannot tell which type of value {token} is.");
                    }
                }
                if (type == typeof(Guid))
                {
                    var text = token.Type == JTokenType.String ? token.Value<string>() : null;
                    if (text == string.Empty) return Guid.Empty;
                    if (Guid.TryParse(text, out var id)) return id;
                    if (group.GroupID == 6 && text != null)
                        return (surface.GetParameter(text) ?? throw new McpException($"No parameter named '{text}' in this graph. Parameters: {string.Join(", ", surface.Parameters.Select(p => p.Name))}.")).ID;
                    return JsonHelper.ResolveAssetGuid(token);
                }
                if (type == typeof(byte[]))
                {
                    if (token.Type == JTokenType.String) return Convert.FromBase64String(token.Value<string>());
                    if (token is JObject) return Encoding.UTF8.GetBytes(token.ToString());
                }
                return JsonHelper.FromJson(token, type);
            }
            catch (Exception ex) when (!(ex is McpException))
            {
                throw new McpException($"Cannot convert {token.ToString(Newtonsoft.Json.Formatting.None)} to {type?.Name ?? "a node value"}: {ex.Message}");
            }
        }

        /// <summary>Settings of a behavior tree node are one JSON object: checks the names and merges them into the current ones.</summary>
        private static byte[] BehaviorTreeData(string className, byte[] current, JObject changes)
        {
            var type = TypeCache.FindAnyType(className) ?? throw new McpException($"Behavior tree node class '{className}' not found.");
            var members = VisjectCatalog.BehaviorTreeMembers(type);
            var data = current != null && current.Length > 0 ? JObject.Parse(Encoding.UTF8.GetString(current)) : new JObject();
            foreach (var change in changes.Properties())
            {
                var member = members.FirstOrDefault(m => string.Equals(m.Name, change.Name, StringComparison.OrdinalIgnoreCase))
                             ?? throw new McpException($"{type.Name} has no setting '{change.Name}'. Available: {string.Join(", ", members.Select(m => m.Name))}.");
                data[member.Name] = change.Value;
            }
            return Encoding.UTF8.GetBytes(data.ToString());
        }

        /// <summary>Finds the value index from a number or from the name of the input that uses it as its default.</summary>
        private static int ValueIndex(string key, int count, IEnumerable<(string Name, int Index)> inputs, string nodeName)
        {
            if (int.TryParse(key, out var index))
            {
                if (index >= 0 && index < count) return index;
                throw new McpException($"Value index {index} out of range ('{nodeName}' has {count} values).");
            }
            var named = inputs.Where(i => i.Index >= 0 && i.Index < count && !string.IsNullOrEmpty(i.Name)).ToList();
            var match = named.Where(i => VisjectCatalog.Normalize(i.Name) == VisjectCatalog.Normalize(key)).ToList();
            if (match.Count > 0) return match[0].Index;
            throw new McpException($"'{nodeName}' has no input value named '{key}'. Named values: {(named.Count > 0 ? string.Join(", ", named.Select(i => i.Name)) : "none")}; or use an index from 0 to {count - 1}.");
        }

        /// <summary>Builds the initial values of a node from its defaults and the given array or {name or index: value} object.</summary>
        private static object[] InitialValues(VisjectSurface surface, GroupArchetype group, NodeArchetype archetype, JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            var defaults = archetype.DefaultValues ?? Array.Empty<object>();
            var values = (object[])defaults.Clone();
            if (group.GroupID == 19 && token is JObject settings)
            {
                values[1] = BehaviorTreeData((string)values[0], values[1] as byte[], settings);
                return values;
            }
            var inputs = (archetype.Elements ?? Array.Empty<NodeElementArchetype>()).Where(e => e.Type == NodeElementType.Input).ToList();
            var changes = new List<KeyValuePair<int, JToken>>();
            if (token is JArray array)
            {
                if (array.Count > values.Length)
                    throw new McpException($"Too many values: '{archetype.Title}' has {values.Length}, got {array.Count}.");
                for (int i = 0; i < array.Count; i++)
                {
                    if (array[i].Type != JTokenType.Null) // null keeps the default
                        changes.Add(new KeyValuePair<int, JToken>(i, array[i]));
                }
            }
            else if (token is JObject named)
            {
                foreach (var p in named.Properties())
                    changes.Add(new KeyValuePair<int, JToken>(ValueIndex(p.Name, values.Length, inputs.Select(e => (e.Text, e.ValueIndex)), archetype.Title), p.Value));
            }
            else
            {
                throw new McpException("'values' must be an array, or an object with input names or value indices as keys.");
            }
            foreach (var change in changes)
            {
                var type = defaults[change.Key]?.GetType() ?? TypeUtils.GetType(inputs.FirstOrDefault(e => e.ValueIndex == change.Key).ConnectionsType);
                values[change.Key] = ConvertValue(surface, group, change.Value, type);
            }
            return values;
        }

        private static JObject SetNodeValue(VisjectSurface surface, JObject args)
        {
            var node = FindNode(surface, args["node"], "node");
            if (args["value"] == null) throw new McpException("Missing 'value'.");
            var values = node.Values ?? Array.Empty<object>();
            object converted;
            int index;
            if (node.GroupArchetype.GroupID == 19 && args["value"] is JObject settings)
            {
                index = 1;
                converted = BehaviorTreeData((string)values[0], values[1] as byte[], settings);
            }
            else
            {
                if (args["index"] == null) throw new McpException("Missing 'index' (value index, or name of the input that uses it).");
                var inputs = Boxes(node).Where(b => !b.IsOutput).ToList();
                index = ValueIndex(args["index"].ToString(), values.Length, inputs.Select(b => (b.Text, b.Archetype.ValueIndex)), node.Title);
                var type = values[index]?.GetType() ?? TypeUtils.GetType(inputs.FirstOrDefault(b => b.Archetype.ValueIndex == index)?.CurrentType ?? ScriptType.Null);
                converted = ConvertValue(surface, node.GroupArchetype, args["value"], type);
            }
            var removed = RemovedLinks(surface, () => node.SetValue(index, converted));
            var result = new JObject { ["node"] = node.ID, ["index"] = index, ["value"] = VisjectCatalog.ValueToJson(node.Values[index]) };
            if (removed.Count > 0) result["removedLinks"] = removed;
            return result;
        }

        // ---- nodes ----

        /// <summary>Spawns a node, away from the existing ones unless a position is given.</summary>
        private static SurfaceNode Spawn(VisjectSurface surface, JObject args, GroupArchetype group, NodeArchetype archetype, object[] values)
        {
            // The engine keeps a half-initialized node in the graph when the count differs.
            int expected = archetype.DefaultValues?.Length ?? 0;
            if (values != null && values.Length != expected)
                throw new McpException($"'{archetype.Title}' needs {expected} values, got {values.Length}.");

            var position = new Float2(JsonHelper.Float(args, "x"), JsonHelper.Float(args, "y"));
            var node = surface.Context.SpawnNode(group, archetype, position, values, spawned =>
            {
                if (args["x"] == null || args["y"] == null)
                    spawned.Location = FreeLocation(surface, spawned);
            });
            if (node == null)
                throw new McpException($"The editor refused to add '{archetype.Title}' (group {group.GroupID}, type {archetype.TypeID}) to this graph.");
            node.UpdateBoxesTypes();
            return node;
        }

        private static Float2 FreeLocation(VisjectSurface surface, SurfaceNode node)
        {
            // Behavior trees and state machines read left to right, the other graphs stack well vertically.
            bool horizontal = surface is BehaviorTreeSurface || VisjectCatalog.IsStateMachineGraph(surface);
            const float margin = 20;
            var bounds = node.Bounds;
            for (int i = 0; i <= surface.Nodes.Count; i++)
            {
                var hit = surface.Nodes.FirstOrDefault(n => n != node && n.Bounds.Intersects(ref bounds));
                if (hit == null) break;
                if (horizontal) bounds.Location.X = hit.Bounds.Right + margin;
                else bounds.Location.Y = hit.Bounds.Bottom + margin;
            }
            return bounds.Location;
        }

        private static JObject AddNode(VisjectSurface surface, JObject args)
        {
            GroupArchetype group;
            NodeArchetype archetype;
            var method = JsonHelper.Str(args, "method");
            var overrideName = JsonHelper.Str(args, "override");
            var parameter = JsonHelper.Str(args, "parameter");
            var name = JsonHelper.Str(args, "name");
            if (new[] { method, overrideName, parameter, name, JsonHelper.Str(args, "type") }.Count(s => !string.IsNullOrEmpty(s)) != 1)
                throw new McpException("Give exactly one of: 'name', 'group' + 'type', 'parameter', 'method' or 'override'.");

            object[] values = null;
            bool isDecorator = false;
            if (!string.IsNullOrEmpty(method) || !string.IsNullOrEmpty(overrideName))
            {
                archetype = VisjectScriptMembers.Archetype(surface, method, overrideName, out group);
            }
            else if (!string.IsNullOrEmpty(parameter))
            {
                ParameterGetter(surface, out group, out archetype);
                values = new[] { ConvertValue(surface, group, parameter, typeof(Guid)) };
            }
            else if (!string.IsNullOrEmpty(name))
            {
                var entry = VisjectCatalog.Find(surface, name);
                group = entry.Group;
                archetype = entry.Node;
                if (entry.Class != null)
                {
                    archetype = (NodeArchetype)archetype.Clone();
                    archetype.DefaultValues[0] = entry.Class.FullName;
                    isDecorator = entry.Category == "Decorator";
                }
            }
            else
            {
                int groupId = JsonHelper.Int(args, "group", -1), typeId = JsonHelper.Int(args, "type");
                if (!VisjectCatalog.FindArchetype(surface, groupId, typeId, out group, out archetype))
                    throw new McpException($"No node with group {groupId} and type {typeId}. Use visject.list_nodes to search the available nodes.");
                if ((archetype.Flags & NodeFlags.NoRemove) != 0 && surface.Nodes.Any(n => n.GroupArchetype.GroupID == groupId && n.Archetype.TypeID == typeId))
                    throw new McpException($"'{archetype.Title}' already exists in this graph and must stay unique.");
                isDecorator = groupId == 19 && typeId == 3;
            }

            SurfaceNode parent = null;
            if (isDecorator)
            {
                if (args["attachTo"] == null) throw new McpException("A decorator must be attached to a node: give its id in 'attachTo'.");
                parent = FindNode(surface, args["attachTo"], "attachTo");
                if (parent.GroupArchetype.GroupID != 19 || parent.Archetype.TypeID != 1)
                    throw new McpException($"Decorators cannot be attached to {Label(parent)}.");
            }

            var node = Spawn(surface, args, group, archetype, InitialValues(surface, group, archetype, args["values"]) ?? values);
            if (parent != null)
            {
                // The parent stores the ids of its decorators.
                var ids = (parent.Values[2] as byte[] ?? Array.Empty<byte>()).Concat(BitConverter.GetBytes(node.ID)).ToArray();
                parent.SetValue(2, ids);
            }
            return NodeJson(surface, node);
        }

        private static JObject DeleteNode(VisjectSurface surface, JObject args)
        {
            var node = FindNode(surface, args["node"], "node");
            bool isTreeRoot = node.GroupArchetype.GroupID == 19 && node.Archetype.TypeID == 2;
            if (isTreeRoot || (node.Archetype.Flags & NodeFlags.NoRemove) != 0)
                throw new McpException($"{Label(node)} is the root/output node of this graph and cannot be deleted.");
            if (node.GroupArchetype.GroupID == 19 && node.Archetype.TypeID == 3)
            {
                foreach (var parent in surface.Nodes.Where(n => RV(n, "DecoratorIds") is List<uint> ids && ids.Contains(node.ID)).ToList())
                    parent.SetValue(2, ((List<uint>)RV(parent, "DecoratorIds")).Where(id => id != node.ID).SelectMany(BitConverter.GetBytes).ToArray());
            }
            surface.Delete(node, true);
            if (surface.Nodes.Contains(node))
                throw new McpException($"The editor refused to delete {Label(node)}.");
            return new JObject { ["deleted"] = true, ["node"] = node.ID };
        }

        // ---- connections ----

        private static JObject Connect(VisjectSurface surface, JObject args)
        {
            var from = FindNode(surface, args["fromNode"], "fromNode");
            var to = FindNode(surface, args["toNode"], "toNode");
            if (IsState(from) || IsState(to))
                return ConnectStates(from, to, args["transition"]);
            if (from == to) throw new McpException("A node cannot be connected to itself.");

            PickBoxes(surface, from, args["fromBox"], to, args["toBox"], out var output, out var input);
            var result = new JObject { ["connected"] = true };
            var link = new Link { Output = output, Input = input };
            result.Merge(link.ToJson());
            result["from"] = $"{Label(output.ParentNode)}, {Label(output)}";
            result["to"] = $"{Label(input.ParentNode)}, {Label(input)}";

            // The engine method toggles: calling it on linked boxes would unlink them.
            if (output.AreConnected(input))
            {
                result["alreadyConnected"] = true;
                return result;
            }
            foreach (var box in new[] { output, input })
            {
                if (box.IsDisabled)
                    throw new McpException($"{Label(box)} of node {Label(box.ParentNode)} is disabled by the current settings (for example the material domain or blend mode).");
            }
            var incompatible = $"Cannot connect {result["from"]} ({TypeName(surface, output) ?? "any"}) to {result["to"]} ({TypeName(surface, input) ?? "any"}): the types are not compatible.";
            if (!output.CanConnectWith(input))
                throw new McpException(incompatible);

            var nodes = new HashSet<SurfaceNode>(surface.Nodes);
            JArray removed;
            try
            {
                removed = RemovedLinks(surface, () => output.Connect(input));
            }
            catch (Exception)
            {
                // The types need a conversion node that this kind of graph does not have.
                throw new McpException(incompatible);
            }
            var cast = surface.Nodes.FirstOrDefault(n => !nodes.Contains(n));
            if (cast != null)
                result["castNode"] = cast.ID; // Inserted by the editor between the two boxes
            else if (!output.AreConnected(input))
                throw new McpException(incompatible);
            if (removed.Count > 0) result["removedLinks"] = removed;
            return result;
        }

        /// <summary>Finds the output and the input to link. The nodes may be given in any order.</summary>
        private static void PickBoxes(VisjectSurface surface, SurfaceNode from, JToken fromToken, SurfaceNode to, JToken toToken, out Box output, out Box input)
        {
            var fromBoxes = MatchBoxes(from, fromToken);
            var toBoxes = MatchBoxes(to, toToken);
            var outputs = fromBoxes.Where(b => b.IsOutput).ToList();
            var inputs = toBoxes.Where(b => !b.IsOutput).ToList();
            bool explicitBoxes = fromToken != null && toToken != null;
            if (explicitBoxes && (outputs.Count == 0 || inputs.Count == 0) && fromBoxes.Any(b => !b.IsOutput) && toBoxes.Any(b => b.IsOutput))
            {
                outputs = toBoxes.Where(b => b.IsOutput).ToList();
                inputs = fromBoxes.Where(b => !b.IsOutput).ToList();
            }
            if (outputs.Count == 0 || inputs.Count == 0)
                throw new McpException($"A link goes from an output to an input. Outputs of {Label(from)}: {ListBoxes(surface, Boxes(from).Where(b => b.IsOutput))}. Inputs of {Label(to)}: {ListBoxes(surface, Boxes(to).Where(b => !b.IsOutput))}.");
            output = PickOne(surface, outputs, "fromBox");
            input = PickOne(surface, inputs, "toBox");
        }

        private static Box PickOne(VisjectSurface surface, List<Box> boxes, string argument)
        {
            if (boxes.Count == 1) return boxes[0];
            var enabled = boxes.Where(b => !b.IsDisabled).ToList();
            if (enabled.Count == 1) return enabled[0];
            throw new McpException($"Several boxes are possible on node {Label(boxes[0].ParentNode)}, choose one with '{argument}': {ListBoxes(surface, boxes)}.");
        }

        private static JObject ConnectStates(SurfaceNode from, SurfaceNode to, JToken settings)
        {
            if (!IsState(from) || !IsState(to))
                throw new McpException("States can only be connected to other states.");
            var source = (IConnectionInstigator)from;
            var result = new JObject { ["connected"] = true, ["fromNode"] = from.ID, ["toNode"] = to.ID };
            if (from != to && source.AreConnected((IConnectionInstigator)to))
                result["alreadyConnected"] = true;
            else if (from == to || !source.CanConnectWith((IConnectionInstigator)to))
                throw new McpException($"Cannot create a transition from {Label(from)} to {Label(to)} (transitions go from Entry, Any or a state to another state).");
            else
                source.Connect((IConnectionInstigator)to);

            var transition = FindTransition(from, to);
            if (transition == null)
            {
                if (settings != null) throw new McpException("The link from Entry only selects the first state, it has no transition settings.");
                result["firstState"] = to.ID;
                return result;
            }
            ApplyTransitionSettings(from, to, settings);
            result["transition"] = TransitionJson(from, FindTransition(from, to));
            return result;
        }

        private static JObject Disconnect(VisjectSurface surface, JObject args)
        {
            var from = FindNode(surface, args["fromNode"], "fromNode");
            var to = args["toNode"] != null ? FindNode(surface, args["toNode"], "toNode") : null;
            if (IsState(from))
                return DisconnectStates(from, to);
            if (to == null && args["toBox"] != null) throw new McpException("'toBox' needs 'toNode'.");

            var fromBoxes = MatchBoxes(from, args["fromBox"]);
            var toBoxes = to != null ? MatchBoxes(to, args["toBox"]) : null;
            var links = Links(surface.Nodes).Where(l => fromBoxes.Contains(l.Output) && (toBoxes == null || toBoxes.Contains(l.Input))
                                                        || fromBoxes.Contains(l.Input) && (toBoxes == null || toBoxes.Contains(l.Output))).ToList();
            if (links.Count == 0)
            {
                var existing = Links(surface.Nodes).Where(l => l.Output.ParentNode == from || l.Input.ParentNode == from).ToList();
                throw new McpException($"No such connection. Links of node {Label(from)}: {(existing.Count > 0 ? string.Join("; ", existing.Select(l => $"{Label(l.Output.ParentNode)} {Label(l.Output)} -> {Label(l.Input.ParentNode)} {Label(l.Input)}")) : "none")}.");
            }
            foreach (var link in links)
            {
                // On linked boxes the engine method removes the link (and records it in the undo history).
                if (link.Output.AreConnected(link.Input))
                    link.Output.Connect(link.Input);
                if (link.Output.AreConnected(link.Input))
                    throw new McpException($"The editor refused to disconnect {Label(link.Output)} from {Label(link.Input)}.");
            }
            return new JObject { ["disconnected"] = links.Count, ["links"] = new JArray(links.Select(l => l.ToJson())) };
        }

        private static JObject DisconnectStates(SurfaceNode from, SurfaceNode to)
        {
            var removed = new JArray();
            if (RV(from, "FirstState") is SurfaceNode first && (to == null || to == first))
            {
                from.RemoveConnections();
                removed.Add(new JObject { ["fromNode"] = from.ID, ["toNode"] = first.ID });
            }
            foreach (var destination in Transitions(from).Select(Destination).Where(d => to == null || d == to).ToList())
            {
                var transition = FindTransition(from, destination);
                transition.GetType().GetMethod("Delete").Invoke(transition, null);
                removed.Add(new JObject { ["fromNode"] = from.ID, ["toNode"] = destination.ID });
            }
            if (removed.Count == 0)
                throw new McpException($"No such transition. Transitions of {Label(from)} go to: {string.Join(", ", Transitions(from).Select(t => Label(Destination(t))).DefaultIfEmpty("nothing"))}.");
            return new JObject { ["disconnected"] = removed.Count, ["links"] = removed };
        }

        // ---- save ----

        private static object Save(JObject args)
        {
            return WhenLoaded(args, (surface, asset, window) =>
            {
                if (window is AssetEditorWindow assetWindow)
                {
                    assetWindow.Save();
                    // Save() reports nothing, but the window stays marked as edited when it fails.
                    if (assetWindow.IsEdited)
                        throw new McpException($"Saving '{asset.Path}' failed (see the editor log).");
                    return new JObject { ["saved"] = asset.Path, ["via"] = "window" };
                }
                if (surface.Save())
                    throw new McpException("Surface save failed.");
                return new JObject { ["saved"] = asset.Path, ["via"] = "surface" };
            });
        }
    }
}
