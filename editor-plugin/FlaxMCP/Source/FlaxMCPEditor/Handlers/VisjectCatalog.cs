using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FlaxEditor.Scripting;
using FlaxEditor.Surface;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Catalogue of the node types that can be placed in a given Visject graph, so nodes can be found
    /// by name instead of by internal group/type ids.
    /// </summary>
    internal static class VisjectCatalog
    {
        /// <summary>One spawnable node type.</summary>
        internal sealed class Entry
        {
            public GroupArchetype Group;
            public NodeArchetype Node;
            public string Title;
            public string Category;
            public string Description;

            /// <summary>Behavior tree node class (null for every other graph type).</summary>
            public Type Class;

            /// <summary>True for nodes the editor menu does not offer directly (they need explicit values).</summary>
            public bool Advanced;

            public string Path => string.IsNullOrEmpty(Title) ? $"{Category}/(untitled)" : $"{Category}/{Title}";

            public override string ToString() => Class != null ? $"'{Title}' ({Class.FullName})" : $"'{Path}' (group {Group.GroupID}, type {Node.TypeID})";
        }

        /// <summary>True for the graph shown when a state machine node is opened (it holds states only).</summary>
        internal static bool IsStateMachineGraph(VisjectSurface surface) => surface.Context?.Context?.GetType().Name == "StateMachine";

        /// <summary>Lists the node types usable in the graph currently opened on the surface.</summary>
        internal static List<Entry> Build(VisjectSurface surface)
        {
            var result = new List<Entry>();
            if (surface is BehaviorTreeSurface)
            {
                AddBehaviorTreeNodes(surface, result);
                return result;
            }

            bool inStateMachine = IsStateMachineGraph(surface);
            bool inTransition = surface.Context?.Context?.GetType().Name == "StateMachineTransition";
            var groups = new List<GroupArchetype>(surface.NodeArchetypes);
            var custom = surface.GetCustomNodes();
            if (custom != null)
                groups.Add(custom);
            foreach (var group in groups)
            {
                if (group.Archetypes == null) continue;
                foreach (var node in group.Archetypes)
                {
                    // Root/output nodes are created by the engine, exactly one per graph.
                    if ((node.Flags & NodeFlags.NoRemove) != 0) continue;
                    if (node.Title != null && node.Title.StartsWith("[deprecated]")) continue;
                    bool isState = group.GroupID == 9 && (node.TypeID == 20 || node.TypeID == 34);
                    if (isState != inStateMachine) continue;
                    if (group.GroupID == 9 && node.TypeID == 23 && !inTransition) continue;
                    if (!surface.CanUseNodeType(group.GroupID, node.TypeID) && !(custom == group && surface.CanUseNodeType(group, node))) continue;
                    bool isModule = group.GroupID == 15;
                    result.Add(new Entry
                    {
                        Group = group,
                        Node = node,
                        Title = node.Title ?? string.Empty,
                        Category = isModule ? ModuleStage(node.TypeID) : group.Name,
                        Description = node.Description,
                        Advanced = (node.Flags & NodeFlags.NoSpawnViaGUI) != 0 && !isModule && !isState && !inTransition,
                    });
                }
            }
            return result;
        }

        /// <summary>Particle modules reuse the same titles in several stages ("Set Color" on init and on update).</summary>
        private static string ModuleStage(ushort typeId)
        {
            switch (typeId / 100)
            {
                case 1: return "Spawn";
                case 2: return "Initialize";
                case 3: return "Update";
                case 4: return "Render";
                default: return "Particle Modules";
            }
        }

        private static void AddBehaviorTreeNodes(VisjectSurface surface, List<Entry> result)
        {
            if (!FindArchetype(surface, 19, 1, out var group, out var node) || !FindArchetype(surface, 19, 3, out _, out var decorator))
                return;
            var excluded = new[] { typeof(BehaviorTreeNode), typeof(BehaviorTreeCompoundNode), typeof(BehaviorTreeRootNode), typeof(BehaviorTreeDecorator) };
            foreach (var type in TypeCache.AllTypes.Distinct())
            {
                if (!typeof(BehaviorTreeNode).IsAssignableFrom(type) || type.IsAbstract || type.IsGenericType || excluded.Contains(type)) continue;
                bool isDecorator = typeof(BehaviorTreeDecorator).IsAssignableFrom(type);
                result.Add(new Entry
                {
                    Group = group,
                    Node = isDecorator ? decorator : node,
                    Title = BehaviorTreeTitle(type),
                    Category = isDecorator ? "Decorator" : typeof(BehaviorTreeCompoundNode).IsAssignableFrom(type) ? "Compound" : "Task",
                    Description = type.GetCustomAttribute<TooltipAttribute>()?.Text,
                    Class = type,
                });
            }
        }

        /// <summary>Same naming rule as the editor menu.</summary>
        private static string BehaviorTreeTitle(Type type)
        {
            var title = type.Name;
            if (title.StartsWith("BehaviorTree")) title = title.Substring(12);
            if (title.EndsWith("Node")) title = title.Substring(0, title.Length - 4);
            if (title.EndsWith("Decorator")) title = title.Substring(0, title.Length - 9);
            return FlaxEditor.Utilities.Utils.GetPropertyNameUI(title);
        }

        /// <summary>Finds an archetype by ids, including the custom nodes of the project (group 13).</summary>
        internal static bool FindArchetype(VisjectSurface surface, int groupId, int typeId, out GroupArchetype group, out NodeArchetype node)
        {
            IEnumerable<GroupArchetype> groups = surface.NodeArchetypes;
            var custom = surface.GetCustomNodes();
            if (custom != null)
                groups = groups.Append(custom);
            foreach (var g in groups)
            {
                if (g.GroupID != groupId || g.Archetypes == null) continue;
                foreach (var n in g.Archetypes)
                {
                    if (n.TypeID != typeId) continue;
                    group = g;
                    node = n;
                    return true;
                }
            }
            group = null;
            node = null;
            return false;
        }

        /// <summary>Lower-cases and drops separators, so "world position", "WorldPosition" and "World-Position" match.</summary>
        internal static string Normalize(string s)
        {
            return s == null ? string.Empty : new string(s.Where(c => !char.IsWhiteSpace(c) && c != '_' && c != '-').Select(char.ToLowerInvariant).ToArray());
        }

        /// <summary>Resolves a node type from its name, "Category/Name", alternative title or behavior tree class.</summary>
        internal static Entry Find(VisjectSurface surface, string name)
        {
            var all = Build(surface);
            var key = Normalize(name);
            if (key.Length == 0) throw new McpException("Empty node name.");

            var matches = all.Where(e => Normalize(e.Title) == key || Normalize(e.Path) == key || Normalize(e.Group.Name + "/" + e.Title) == key
                                         || e.Class != null && (Normalize(e.Class.Name) == key || Normalize(e.Class.FullName) == key)).ToList();
            if (matches.Count == 0)
                matches = all.Where(e => e.Node.AlternativeTitles != null && e.Node.AlternativeTitles.Any(t => Normalize(t) == key)).ToList();
            if (matches.Count > 1 && matches.Any(e => !e.Advanced))
                matches.RemoveAll(e => e.Advanced);
            if (matches.Count == 1)
                return matches[0];
            if (matches.Count > 1)
                throw new McpException($"Several nodes are named '{name}': {string.Join(", ", matches)}. Use \"Category/Name\" or the group/type ids.");

            var close = Search(all, name).Take(8).ToList();
            if (close.Count == 0)
                close = all.Where(e => CommonPrefix(Normalize(e.Title), key) >= 4).OrderByDescending(e => CommonPrefix(Normalize(e.Title), key)).Take(8).ToList();
            throw new McpException($"No node named '{name}' can be placed in this graph."
                                   + (close.Count > 0 ? $" Closest: {string.Join(", ", close)}." : string.Empty)
                                   + " Use visject.list_nodes to search the available nodes.");
        }

        private static int CommonPrefix(string a, string b)
        {
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            return i;
        }

        /// <summary>Filters by words (all must match) and puts the best title matches first.</summary>
        internal static IEnumerable<Entry> Search(IEnumerable<Entry> entries, string text)
        {
            var words = (text ?? string.Empty).ToLowerInvariant().Split(new[] { ' ', '/', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return entries;
            var key = Normalize(text);
            return entries.Select(e =>
            {
                var alternatives = e.Node.AlternativeTitles != null ? string.Join(" ", e.Node.AlternativeTitles) : string.Empty;
                var names = $"{e.Path} {e.Group.Name} {alternatives} {e.Class?.FullName}".ToLowerInvariant();
                var title = Normalize(e.Title);
                int rank;
                if (title == key) rank = 0;
                else if (title.StartsWith(key)) rank = 1;
                else if (title.Contains(key)) rank = 2;
                else if (words.All(w => names.Contains(w)) || Normalize(alternatives).Contains(key)) rank = 3;
                else if (words.All(w => (names + " " + e.Description).ToLowerInvariant().Contains(w))) rank = 4;
                else rank = -1;
                return (e, rank);
            }).Where(x => x.rank >= 0).OrderBy(x => x.rank).Select(x => x.e);
        }

        /// <summary>Readable type of a box, or what an untyped box accepts.</summary>
        internal static string TypeName(VisjectSurface surface, ScriptType type, ConnectionsHint hint)
        {
            if (type != ScriptType.Null)
            {
                var name = surface.GetTypeName(type);
                return string.IsNullOrEmpty(name) ? "Flow" : name;
            }
            return hint == ConnectionsHint.None ? null : $"any ({hint})";
        }

        /// <summary>JSON description of a node type.</summary>
        internal static JObject Describe(VisjectSurface surface, Entry entry, bool details)
        {
            var o = new JObject
            {
                ["name"] = entry.Title,
                ["category"] = entry.Category,
                ["group"] = entry.Group.GroupID,
                ["type"] = entry.Node.TypeID,
            };
            if (entry.Class != null) o["class"] = entry.Class.FullName;
            if (entry.Advanced) o["advanced"] = true;
            if (!details) return o;

            if (!string.IsNullOrEmpty(entry.Description)) o["description"] = entry.Description;
            if (entry.Class != null)
            {
                // The settings are stored as JSON inside the node: expose the editable members instead of the raw values.
                o["values"] = new JArray(BehaviorTreeMembers(entry.Class).Select(m => new JObject { ["name"] = m.Name, ["type"] = MemberType(m).Name }));
                return o;
            }
            var inputs = new JArray();
            var outputs = new JArray();
            var valueNames = new Dictionary<int, string>();
            foreach (var e in entry.Node.Elements ?? Array.Empty<NodeElementArchetype>())
            {
                bool isInput = e.Type == NodeElementType.Input;
                if (!isInput && e.Type != NodeElementType.Output) continue;
                var box = new JObject
                {
                    ["box"] = e.BoxID,
                    ["name"] = e.Text,
                    ["type"] = TypeName(surface, e.ConnectionsType, entry.Node.ConnectionsHints),
                };
                if (isInput && e.ValueIndex >= 0 && entry.Node.DefaultValues != null && e.ValueIndex < entry.Node.DefaultValues.Length)
                {
                    box["valueIndex"] = e.ValueIndex;
                    valueNames[e.ValueIndex] = e.Text;
                }
                (isInput ? inputs : outputs).Add(box);
            }
            o["inputs"] = inputs;
            o["outputs"] = outputs;
            if (entry.Node.DefaultValues != null)
            {
                var values = new JArray();
                for (int i = 0; i < entry.Node.DefaultValues.Length; i++)
                {
                    var value = entry.Node.DefaultValues[i];
                    // Reserved slots of variable-size nodes carry no information.
                    if (value == null && !valueNames.ContainsKey(i) && i > 0) continue;
                    var v = new JObject { ["index"] = i };
                    if (valueNames.TryGetValue(i, out var valueName) && !string.IsNullOrEmpty(valueName)) v["name"] = valueName;
                    v["type"] = value?.GetType().Name;
                    v["default"] = ValueToJson(value);
                    values.Add(v);
                }
                o["values"] = values;
            }
            return o;
        }

        /// <summary>Node values may hold binary blobs (sub-graphs, signatures, JSON settings): keep the output readable.</summary>
        internal static JToken ValueToJson(object value)
        {
            if (value is byte[] bytes)
            {
                if (bytes.Length > 1 && bytes[0] == '{')
                {
                    try { return JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes)); }
                    catch (Newtonsoft.Json.JsonException) { }
                }
                return new JValue($"byte[{bytes.Length}]");
            }
            return JsonHelper.ToJson(value);
        }

        /// <summary>Settings of a behavior tree node class that are saved with the graph.</summary>
        internal static List<MemberInfo> BehaviorTreeMembers(Type type)
        {
            var result = new List<MemberInfo>();
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance))
            {
                // Members declared by the engine object base class (ID, Tag...) are not node settings.
                if (member.DeclaringType == null || !typeof(BehaviorTreeNode).IsAssignableFrom(member.DeclaringType)) continue;
                if (member.GetCustomAttribute<HideInEditorAttribute>() != null || member.GetCustomAttribute<NoSerializeAttribute>() != null) continue;
                if (member is FieldInfo f && !f.IsInitOnly || member is PropertyInfo p && p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
                    result.Add(member);
            }
            return result;
        }

        internal static Type MemberType(MemberInfo member) => member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
    }
}
