using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FlaxEditor.Scripting;
using FlaxEditor.Surface;
using FlaxEngine.Utilities;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Builds the visual script nodes that call or override a C# method, the same way the editor menu does:
    /// the node type is generic, the method is stored in its values.
    /// </summary>
    internal static class VisjectScriptMembers
    {
        /// <summary>Returns a node type prepared for "Type.Method", "Type.Method(int, string)" or an override name.</summary>
        internal static NodeArchetype Archetype(VisjectSurface surface, string method, string overrideName, out GroupArchetype group)
        {
            if (!(surface is VisualScriptSurface scriptSurface))
                throw new McpException("'method' and 'override' only apply to visual scripts.");
            if (!VisjectCatalog.FindArchetype(surface, 16, string.IsNullOrEmpty(method) ? 3 : 4, out group, out var generic))
                throw new McpException("This editor version has no method nodes.");
            var node = (NodeArchetype)generic.Clone();
            ScriptMemberInfo member;
            if (string.IsNullOrEmpty(method))
            {
                member = FindOverride(scriptSurface, overrideName);
                node.DefaultValues[0] = member.Name;
                node.DefaultValues[1] = member.GetParameters().Length;
                node.Title = "Override " + member.Name;
            }
            else
            {
                member = FindMethod(method);
                node.DefaultValues[0] = member.DeclaringType.TypeName;
                node.DefaultValues[1] = member.Name;
                node.DefaultValues[2] = member.GetParameters().Length;
                node.Title = member.Name;
            }
            node.Tag = member;
            return node;
        }

        private static bool IsValid(ScriptMemberInfo member, string rule)
        {
            // The editor decides which methods a visual script can use.
            var utils = typeof(VisjectSurface).Assembly.GetType("FlaxEditor.Surface.SurfaceUtils");
            var check = utils?.GetMethod(rule, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                        ?? throw new McpException("This editor version does not expose the visual script method rules.");
            return (bool)check.Invoke(null, new object[] { member, null });
        }

        private static ScriptMemberInfo FindOverride(VisualScriptSurface surface, string name)
        {
            if (!surface.Script || surface.Script.WaitForLoaded(1000))
                throw new McpException("The visual script asset is not loaded.");
            var baseType = TypeUtils.GetType(surface.Script.Meta.BaseTypename);
            if (!baseType)
                throw new McpException($"Base class '{surface.Script.Meta.BaseTypename}' not found.");
            var methods = baseType.GetMembers(BindingFlags.Public | BindingFlags.Instance).Where(m => IsValid(m, "IsValidVisualScriptOverrideMethod")).ToList();
            var member = methods.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
            if (!member)
                throw new McpException($"{baseType.Name} has no overridable method '{name}'. Available: {string.Join(", ", methods.Select(m => m.Name).Distinct())}.");
            var existing = surface.Nodes.FirstOrDefault(n => n.GroupArchetype.GroupID == 16 && n.Archetype.TypeID == 3
                                                             && (string)n.Values[0] == member.Name && (int)n.Values[1] == member.GetParameters().Length);
            if (existing != null)
                throw new McpException($"'{member.Name}' is already overridden in this graph (node {existing.ID}).");
            return member;
        }

        private static ScriptMemberInfo FindMethod(string text)
        {
            string[] signature = null;
            var open = text.IndexOf('(');
            if (open >= 0)
            {
                signature = text.Substring(open + 1).TrimEnd(')', ' ').Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
                text = text.Substring(0, open);
            }
            text = text.Trim();
            var dot = text.LastIndexOf('.');
            if (dot <= 0)
                throw new McpException("Write the method as Type.Method, for example FlaxEngine.Debug.Log.");
            string typeName = text.Substring(0, dot), methodName = text.Substring(dot + 1);
            var type = TypeCache.FindAnyType(typeName) ?? TypeCache.FindAnyType("FlaxEngine." + typeName) ?? throw new McpException($"Type '{typeName}' not found.");

            // The node needs the type that declares the method.
            var usable = new List<ScriptMemberInfo>();
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var info in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (info.IsGenericMethod || info.GetBaseDefinition().DeclaringType != info.DeclaringType) continue;
                    var member = new ScriptMemberInfo(info);
                    if (IsValid(member, "IsValidVisualScriptInvokeMethod"))
                        usable.Add(member);
                }
            }
            var named = usable.Where(m => string.Equals(m.Name, methodName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 0)
            {
                var close = usable.Select(m => m.Name).Distinct().Where(n => n.IndexOf(methodName, StringComparison.OrdinalIgnoreCase) >= 0).Take(20).ToList();
                throw new McpException($"{type.FullName} has no method '{methodName}' usable in a visual script." + (close.Count > 0 ? $" Similar: {string.Join(", ", close)}." : string.Empty));
            }
            var matches = named;
            if (signature != null)
                matches = named.Where(m => m.GetParameters().Select(p => Alias(p.Type)).SequenceEqual(signature, StringComparer.OrdinalIgnoreCase)
                                           || m.GetParameters().Select(p => p.Type.Name).SequenceEqual(signature, StringComparer.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1)
                return matches[0];
            throw new McpException($"{(matches.Count == 0 ? "No overload matches" : "Several overloads match")}, choose one with its parameter types: {string.Join("; ", named.Select(Signature))}.");
        }

        private static string Signature(ScriptMemberInfo member) => $"{member.DeclaringType.Name}.{member.Name}({string.Join(", ", member.GetParameters().Select(p => Alias(p.Type)))})";

        private static string Alias(ScriptType type)
        {
            if (type.Type == typeof(object)) return "object";
            if (type.Type == typeof(string)) return "string";
            if (type.Type == typeof(bool)) return "bool";
            if (type.Type == typeof(int)) return "int";
            if (type.Type == typeof(uint)) return "uint";
            if (type.Type == typeof(float)) return "float";
            if (type.Type == typeof(double)) return "double";
            return type.Name;
        }
    }
}
