using System;
using System.Reflection;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Reflection helpers to read/write public properties and fields of engine objects from JSON.
    /// Flax gameplay scripts commonly expose public fields, so both are supported.
    /// </summary>
    public static class Reflect
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;

        private static MemberInfo FindMember(Type type, string name)
        {
            var prop = type.GetProperty(name, Flags);
            if (prop != null) return prop;
            var field = type.GetField(name, Flags);
            if (field != null) return field;
            throw new McpException($"Property or field '{name}' not found on {type.Name}. Use component.get_property without 'property' to list members.");
        }

        private static Type MemberType(MemberInfo member)
        {
            return member is PropertyInfo p ? p.PropertyType : ((FieldInfo)member).FieldType;
        }

        /// <summary>Gets a property/field value as JSON.</summary>
        public static JToken Get(object target, string name)
        {
            var member = FindMember(target.GetType(), name);
            var value = member is PropertyInfo p ? p.GetValue(target) : ((FieldInfo)member).GetValue(target);
            return JsonHelper.ToJson(value);
        }

        /// <summary>Sets a property/field value from JSON (no undo recording here).</summary>
        public static void Set(object target, string name, JToken value)
        {
            var member = FindMember(target.GetType(), name);
            if (member is PropertyInfo p)
            {
                if (!p.CanWrite)
                    throw new McpException($"Property '{name}' is read-only.");
                p.SetValue(target, JsonHelper.FromJson(value, p.PropertyType));
            }
            else
            {
                var f = (FieldInfo)member;
                if (f.IsInitOnly)
                    throw new McpException($"Field '{name}' is read-only.");
                f.SetValue(target, JsonHelper.FromJson(value, f.FieldType));
            }
        }

        /// <summary>Lists public instance properties and fields with their types and optionally current values.</summary>
        public static JArray ListProperties(object target, bool includeValues)
        {
            var arr = new JArray();
            var type = target.GetType();
            foreach (var prop in type.GetProperties(Flags))
            {
                if (prop.GetIndexParameters().Length > 0) continue;
                var obj = new JObject
                {
                    ["name"] = prop.Name,
                    ["type"] = prop.PropertyType.Name,
                    ["kind"] = "property",
                    ["canRead"] = prop.CanRead,
                    ["canWrite"] = prop.CanWrite,
                };
                if (includeValues && prop.CanRead)
                {
                    try { obj["value"] = JsonHelper.ToJson(prop.GetValue(target)); }
                    catch (Exception ex) { obj["valueError"] = ex.Message; }
                }
                arr.Add(obj);
            }
            foreach (var field in type.GetFields(Flags))
            {
                var obj = new JObject
                {
                    ["name"] = field.Name,
                    ["type"] = field.FieldType.Name,
                    ["kind"] = "field",
                    ["canRead"] = true,
                    ["canWrite"] = !field.IsInitOnly,
                };
                if (includeValues)
                {
                    try { obj["value"] = JsonHelper.ToJson(field.GetValue(target)); }
                    catch (Exception ex) { obj["valueError"] = ex.Message; }
                }
                arr.Add(obj);
            }
            return arr;
        }

        /// <summary>Resolves a component of an actor: the actor itself ("actor"), a child actor or script by GUID or type name.</summary>
        public static object ResolveComponent(Actor actor, JToken component)
        {
            if (component == null || component.Type == JTokenType.Null)
                throw new McpException("Missing 'component' (actor id, script id, type name, or 'actor').");
            string s;
            if (component.Type == JTokenType.Object)
                s = (component["id"] ?? component["type"] ?? component["name"])?.Value<string>();
            else
                s = component.Value<string>();
            if (string.IsNullOrEmpty(s))
                throw new McpException("Empty component reference.");

            if (string.Equals(s, "actor", StringComparison.OrdinalIgnoreCase))
                return actor;

            if (Guid.TryParse(s, out var id))
            {
                var obj = FlaxEngine.Object.TryFind<FlaxEngine.Object>(ref id);
                if (obj == null)
                    throw new McpException($"Component not found: {id}");
                if (obj is Actor a && a != actor && !actor.HasActorInHierarchy(a))
                    throw new McpException($"Actor '{a.Name}' is not part of '{actor.Name}' hierarchy.");
                if (obj is Script sc && sc.Actor != actor)
                    throw new McpException($"Script belongs to actor '{sc.Actor?.Name}', not '{actor.Name}'.");
                return obj;
            }

            var scriptType = TypeCache.FindScriptType(s);
            if (scriptType != null)
            {
                var script = actor.GetScript(scriptType);
                if (script != null) return script;
            }
            var actorType = TypeCache.FindActorType(s);
            if (actorType != null)
            {
                if (actorType.IsInstanceOfType(actor)) return actor;
                var child = actor.GetChild(actorType);
                if (child != null) return child;
            }
            throw new McpException($"Component '{s}' not found on actor '{actor.Name}'. Use component.list to inspect.");
        }
    }
}