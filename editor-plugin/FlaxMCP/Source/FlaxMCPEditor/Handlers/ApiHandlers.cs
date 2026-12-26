using System;
using System.Linq;
using System.Reflection;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Generic reflection access to the whole engine C# API: type discovery, method calls,
    /// static/instance property access and object creation. Complements the curated tools
    /// so that any engine feature is reachable even without a dedicated command.
    /// </summary>
    public static class ApiHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("api.list_types", ListTypes);
            bridge.Register("api.type_info", TypeInfo);
            bridge.Register("api.call", Call);
            bridge.Register("api.get_property", GetProperty);
            bridge.Register("api.set_property", SetProperty);
            bridge.Register("api.create_object", CreateObject);
            bridge.Register("api.create_virtual_asset", CreateVirtualAsset);
        }

        private static Type ResolveType(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new McpException("Missing 'type' (e.g. FlaxEngine.Time, FlaxEngine.Physics, FlaxEditor.Editor).");
            var type = TypeCache.FindAnyType(name);
            if (type == null)
                throw new McpException($"Type '{name}' not found. Use api.list_types to discover types.");
            return type;
        }

        private static object ListTypes(JObject args)
        {
            var nameContains = JsonHelper.Str(args, "nameContains");
            var assembly = JsonHelper.Str(args, "assembly");
            var baseType = JsonHelper.Str(args, "baseType");
            int limit = JsonHelper.Int(args, "limit", 500);
            Type baseFilter = null;
            if (!string.IsNullOrEmpty(baseType))
            {
                baseFilter = ResolveType(baseType);
            }
            var arr = new JArray();
            foreach (var t in TypeCache.AllTypes.OrderBy(t => t.FullName))
            {
                if (arr.Count >= limit) break;
                if (!string.IsNullOrEmpty(nameContains) && t.FullName.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.IsNullOrEmpty(assembly) && t.Assembly.GetName().Name.IndexOf(assembly, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (baseFilter != null && !baseFilter.IsAssignableFrom(t)) continue;
                arr.Add(new JObject
                {
                    ["type"] = t.FullName,
                    ["kind"] = t.IsEnum ? "enum" : t.IsInterface ? "interface" : t.IsValueType ? "struct" : "class",
                    ["assembly"] = t.Assembly.GetName().Name,
                });
            }
            return new JObject { ["types"] = arr, ["count"] = arr.Count, ["limit"] = limit };
        }

        private static string TypeName(Type t)
        {
            if (t.IsGenericType)
            {
                var name = t.Name;
                var idx = name.IndexOf('`');
                if (idx > 0) name = name.Substring(0, idx);
                return name + "<" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ">";
            }
            if (t.IsArray) return TypeName(t.GetElementType()) + "[]";
            if (t.IsByRef) return "ref " + TypeName(t.GetElementType());
            return t.Name;
        }

        private static object TypeInfo(JObject args)
        {
            var type = ResolveType(JsonHelper.Str(args, "type"));
            bool inherited = JsonHelper.Bool(args, "includeInherited");
            var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            if (!inherited) flags |= BindingFlags.DeclaredOnly;

            var obj = new JObject
            {
                ["type"] = type.FullName,
                ["baseType"] = type.BaseType?.FullName,
                ["assembly"] = type.Assembly.GetName().Name,
                ["isEnum"] = type.IsEnum,
            };
            if (type.IsEnum)
            {
                obj["values"] = new JArray(Enum.GetNames(type));
                return obj;
            }

            var methods = new JArray();
            foreach (var m in type.GetMethods(flags).Where(m => !m.IsSpecialName).OrderBy(m => m.Name).Take(400))
            {
                methods.Add(new JObject
                {
                    ["name"] = m.Name,
                    ["static"] = m.IsStatic,
                    ["return"] = TypeName(m.ReturnType),
                    ["parameters"] = new JArray(m.GetParameters().Select(p => new JObject
                    {
                        ["name"] = p.Name,
                        ["type"] = TypeName(p.ParameterType),
                        ["optional"] = p.IsOptional,
                    })),
                });
            }
            obj["methods"] = methods;

            var props = new JArray();
            foreach (var p in type.GetProperties(flags).OrderBy(p => p.Name).Take(400))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                props.Add(new JObject
                {
                    ["name"] = p.Name,
                    ["type"] = TypeName(p.PropertyType),
                    ["static"] = (p.GetMethod ?? p.SetMethod)?.IsStatic ?? false,
                    ["canRead"] = p.CanRead,
                    ["canWrite"] = p.CanWrite,
                });
            }
            obj["properties"] = props;

            var fields = new JArray();
            foreach (var f in type.GetFields(flags).OrderBy(f => f.Name).Take(200))
            {
                fields.Add(new JObject { ["name"] = f.Name, ["type"] = TypeName(f.FieldType), ["static"] = f.IsStatic });
            }
            obj["fields"] = fields;

            var events = new JArray();
            foreach (var e in type.GetEvents(flags).OrderBy(e => e.Name).Take(200))
            {
                events.Add(new JObject { ["name"] = e.Name, ["handler"] = TypeName(e.EventHandlerType) });
            }
            obj["events"] = events;
            return obj;
        }

        /// <summary>Resolves the instance target of a call: GUID, actor name/path, or {actor, component}.</summary>
        private static object ResolveTarget(JToken target)
        {
            if (target == null || target.Type == JTokenType.Null)
                return null;
            if (target.Type == JTokenType.Object)
            {
                var actorToken = target["actor"] ?? target["actorId"];
                if (actorToken == null)
                    throw new McpException("Target object must contain 'actor' and optional 'component'.");
                var actor = ActorResolver.Resolve(actorToken);
                var component = target["component"];
                return component != null ? Reflect.ResolveComponent(actor, component) : actor;
            }
            var s = target.Value<string>();
            if (Guid.TryParse(s, out var id))
            {
                var obj = FlaxEngine.Object.TryFind<FlaxEngine.Object>(ref id);
                if (obj == null)
                    throw new McpException($"Object not found: {id}");
                return obj;
            }
            return ActorResolver.Resolve(s);
        }

        private static object Call(JObject args)
        {
            var methodName = JsonHelper.Str(args, "method");
            if (string.IsNullOrEmpty(methodName))
                throw new McpException("Missing 'method'.");
            var target = ResolveTarget(args["target"]);
            var type = target != null ? target.GetType() : ResolveType(JsonHelper.Str(args, "type"));
            var argsArr = args["args"] as JArray ?? new JArray();

            var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(m => m.Name == methodName && !m.IsSpecialName)
                .ToArray();
            if (candidates.Length == 0)
                throw new McpException($"Method '{methodName}' not found on {type.Name}. Use api.type_info to list methods.");

            MethodInfo chosen = null;
            foreach (var m in candidates)
            {
                var ps = m.GetParameters();
                int required = ps.Count(p => !p.IsOptional);
                if (argsArr.Count < required || argsArr.Count > ps.Length) continue;
                if (ps.Any(p => p.ParameterType.IsByRef)) continue;
                if (m.IsStatic == (target != null)) continue;
                chosen = m;
                break;
            }
            if (chosen == null)
                throw new McpException($"No overload of '{methodName}' on {type.Name} matches {argsArr.Count} argument(s) (ref/out parameters are not supported; use code.execute instead).");

            var parameters = chosen.GetParameters();
            var values = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                if (i < argsArr.Count)
                    values[i] = JsonHelper.FromJson(argsArr[i], parameters[i].ParameterType);
                else
                    values[i] = parameters[i].DefaultValue;
            }

            object result;
            try
            {
                result = chosen.Invoke(target, values);
            }
            catch (TargetInvocationException ex)
            {
                throw new McpException($"{methodName} threw: {ex.InnerException?.Message ?? ex.Message}");
            }
            return new JObject
            {
                ["method"] = $"{type.Name}.{methodName}",
                ["result"] = JsonHelper.ToJson(result),
            };
        }

        private static object GetProperty(JObject args)
        {
            var target = ResolveTarget(args["target"]);
            var type = target != null ? target.GetType() : ResolveType(JsonHelper.Str(args, "type"));
            var name = JsonHelper.Str(args, "property");
            if (string.IsNullOrEmpty(name))
                throw new McpException("Missing 'property'.");
            var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.IgnoreCase;
            var prop = type.GetProperty(name, flags);
            if (prop == null || !prop.CanRead)
                throw new McpException($"Readable property '{name}' not found on {type.Name}.");
            var instance = prop.GetMethod.IsStatic ? null : target;
            if (!prop.GetMethod.IsStatic && instance == null)
                throw new McpException($"Property '{name}' is instance-level; provide 'target'.");
            return new JObject { ["property"] = name, ["value"] = JsonHelper.ToJson(prop.GetValue(instance)) };
        }

        private static object SetProperty(JObject args)
        {
            var target = ResolveTarget(args["target"]);
            var type = target != null ? target.GetType() : ResolveType(JsonHelper.Str(args, "type"));
            var name = JsonHelper.Str(args, "property");
            if (string.IsNullOrEmpty(name))
                throw new McpException("Missing 'property'.");
            var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.IgnoreCase;
            var prop = type.GetProperty(name, flags);
            if (prop == null || !prop.CanWrite)
                throw new McpException($"Writable property '{name}' not found on {type.Name}.");
            var instance = prop.SetMethod.IsStatic ? null : target;
            if (!prop.SetMethod.IsStatic && instance == null)
                throw new McpException($"Property '{name}' is instance-level; provide 'target'.");
            prop.SetValue(instance, JsonHelper.FromJson(args["value"], prop.PropertyType));
            return new JObject { ["property"] = name, ["value"] = JsonHelper.ToJson(prop.GetValue(instance)) };
        }

        private static object CreateObject(JObject args)
        {
            var type = ResolveType(JsonHelper.Str(args, "type"));
            var obj = FlaxEngine.Object.New(type);
            if (obj == null)
                throw new McpException($"Failed to create object of type '{type.FullName}' (must derive from FlaxEngine.Object).");
            return JsonHelper.ToJson(obj);
        }

        private static object CreateVirtualAsset(JObject args)
        {
            var type = ResolveType(JsonHelper.Str(args, "type"));
            var asset = Content.CreateVirtualAsset(type);
            if (asset == null)
                throw new McpException($"Failed to create virtual asset of type '{type.FullName}'.");
            return JsonHelper.ToJson(asset);
        }
    }
}