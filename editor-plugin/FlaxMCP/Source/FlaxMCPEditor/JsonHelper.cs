using System;
using System.Collections;
using System.Collections.Generic;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// JSON conversion between MCP payloads and Flax Engine types.
    /// Serialization is intentionally shallow for engine objects to avoid touching native resources.
    /// </summary>
    public static class JsonHelper
    {
        /// <summary>Converts a value to a JSON token (safe for engine objects).</summary>
        public static JToken ToJson(object value)
        {
            return ToJson(value, 0);
        }

        private static JToken ToJson(object value, int depth)
        {
            if (value == null) return JValue.CreateNull();
            if (depth > 8) return new JValue(value.ToString());
            if (value is JToken jt) return jt;
            if (value is Type tt) return new JValue(tt.FullName);
            if (value is string s) return new JValue(s);
            if (value is bool b) return new JValue(b);
            if (value is Guid g) return new JValue(g.ToString());
            if (value is DateTime dt) return new JValue(dt.ToString("o"));
            if (value is TimeSpan ts) return new JValue(ts.ToString());
            var type = value.GetType();
            if (type.IsEnum) return new JValue(value.ToString());
            if (value is Vector3 v3) return new JObject { ["x"] = v3.X, ["y"] = v3.Y, ["z"] = v3.Z };
            if (value is Float3 f3) return new JObject { ["x"] = f3.X, ["y"] = f3.Y, ["z"] = f3.Z };
            if (value is Int3 i3) return new JObject { ["x"] = i3.X, ["y"] = i3.Y, ["z"] = i3.Z };
            if (value is Vector2 v2) return new JObject { ["x"] = v2.X, ["y"] = v2.Y };
            if (value is Float2 f2) return new JObject { ["x"] = f2.X, ["y"] = f2.Y };
            if (value is Int2 i2) return new JObject { ["x"] = i2.X, ["y"] = i2.Y };
            if (value is Vector4 v4) return new JObject { ["x"] = v4.X, ["y"] = v4.Y, ["z"] = v4.Z, ["w"] = v4.W };
            if (value is Float4 f4) return new JObject { ["x"] = f4.X, ["y"] = f4.Y, ["z"] = f4.Z, ["w"] = f4.W };
            if (value is Quaternion q)
            {
                var euler = q.EulerAngles;
                return new JObject
                {
                    ["x"] = q.X, ["y"] = q.Y, ["z"] = q.Z, ["w"] = q.W,
                    ["eulerAngles"] = new JObject { ["x"] = euler.X, ["y"] = euler.Y, ["z"] = euler.Z },
                };
            }
            if (value is Color c) return new JObject { ["r"] = c.R, ["g"] = c.G, ["b"] = c.B, ["a"] = c.A };
            if (value is Color32 c32) return new JObject { ["r"] = (int)c32.R, ["g"] = (int)c32.G, ["b"] = (int)c32.B, ["a"] = (int)c32.A };
            if (value is Transform t)
            {
                return new JObject
                {
                    ["position"] = ToJson(t.Translation, depth + 1),
                    ["orientation"] = ToJson(t.Orientation, depth + 1),
                    ["scale"] = ToJson(t.Scale, depth + 1),
                };
            }
            if (value is BoundingBox bb) return new JObject { ["minimum"] = ToJson(bb.Minimum, depth + 1), ["maximum"] = ToJson(bb.Maximum, depth + 1) };
            if (value is BoundingSphere bs) return new JObject { ["center"] = ToJson(bs.Center, depth + 1), ["radius"] = bs.Radius };
            if (value is Ray ray) return new JObject { ["origin"] = ToJson(ray.Position, depth + 1), ["direction"] = ToJson(ray.Direction, depth + 1) };
            if (value is RayCastHit hit)
            {
                return new JObject
                {
                    ["point"] = ToJson(hit.Point, depth + 1),
                    ["normal"] = ToJson(hit.Normal, depth + 1),
                    ["distance"] = hit.Distance,
                    ["collider"] = ToJson(hit.Collider, depth + 1),
                };
            }
            if (value is Matrix m)
                return new JArray(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
            if (value is GraphParameter gp)
            {
                return new JObject
                {
                    ["identifier"] = gp.Identifier.ToString(),
                    ["name"] = gp.Name,
                    ["type"] = gp.TypeTypeName,
                    ["isPublic"] = gp.IsPublic,
                    ["value"] = ToJson(gp.Value, depth + 1),
                };
            }
            if (value is Actor a) return ActorJson(a);
            if (value is Script sc)
            {
                return new JObject
                {
                    ["id"] = sc.ID.ToString(),
                    ["type"] = sc.GetType().FullName,
                    ["enabled"] = sc.Enabled,
                    ["actor"] = sc.Actor != null ? sc.Actor.ID.ToString() : null,
                };
            }
            if (value is Asset asset)
            {
                return new JObject
                {
                    ["id"] = asset.ID.ToString(),
                    ["path"] = asset.Path,
                    ["typeName"] = asset.TypeName,
                    ["isLoaded"] = asset.IsLoaded,
                };
            }
            if (value is FlaxEditor.Content.ContentItem ci)
            {
                var obj = new JObject
                {
                    ["path"] = ci.Path,
                    ["name"] = ci.ShortName,
                    ["itemType"] = ci.ItemType.ToString(),
                };
                if (ci is FlaxEditor.Content.AssetItem ai)
                {
                    obj["id"] = ai.ID.ToString();
                    obj["typeName"] = ai.TypeName;
                }
                return obj;
            }
            if (value is FlaxEngine.Object fo)
            {
                return new JObject { ["id"] = fo.ID.ToString(), ["type"] = fo.TypeName };
            }
            if (value is IDictionary dict)
            {
                var obj = new JObject();
                foreach (DictionaryEntry entry in dict)
                    obj[entry.Key.ToString()] = ToJson(entry.Value, depth + 1);
                return obj;
            }
            if (value is IEnumerable en)
            {
                var arr = new JArray();
                int count = 0;
                foreach (var item in en)
                {
                    if (++count > 1000) break;
                    arr.Add(ToJson(item, depth + 1));
                }
                return arr;
            }
            if (type.IsPrimitive || value is decimal)
                return JToken.FromObject(value);
            // Plain objects and structs (anonymous types, DTOs, engine info structs):
            // serialize public readable properties and public fields.
            var props = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            var fields = type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (props.Length > 0 || fields.Length > 0)
            {
                var obj = new JObject();
                foreach (var prop in props)
                {
                    if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
                    try { obj[prop.Name] = ToJson(prop.GetValue(value), depth + 1); }
                    catch { }
                }
                foreach (var field in fields)
                {
                    if (obj.ContainsKey(field.Name)) continue;
                    try { obj[field.Name] = ToJson(field.GetValue(value), depth + 1); }
                    catch { }
                }
                return obj;
            }
            return new JValue(value.ToString());
        }

        /// <summary>Compact actor description used in most responses.</summary>
        public static JObject ActorJson(Actor a)
        {
            if (a == null) return null;
            return new JObject
            {
                ["id"] = a.ID.ToString(),
                ["name"] = a.Name,
                ["type"] = a.GetType().FullName,
                ["isActive"] = a.IsActive,
                ["path"] = ActorResolver.PathOf(a),
            };
        }

        /// <summary>Converts a JSON token to the given target type.</summary>
        public static object FromJson(JToken token, Type type)
        {
            if (type == typeof(JToken) || type == typeof(JObject) || type == typeof(JArray))
                return token;
            if (token == null || token.Type == JTokenType.Null)
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            if (type == typeof(object))
                return token.ToObject<object>();
            if (type == typeof(string))
                return token.Value<string>();
            if (type == typeof(Guid))
                return Guid.Parse(token.Value<string>());
            if (type.IsEnum)
            {
                if (token.Type == JTokenType.String)
                    return Enum.Parse(type, token.Value<string>(), true);
                return Enum.ToObject(type, token.Value<long>());
            }
            if (type == typeof(Vector3)) return Vec3(token);
            if (type == typeof(Float3)) { var v = Vec3(token); return new Float3(v.X, v.Y, v.Z); }
            if (type == typeof(Int3)) { var v = Vec3(token); return new Int3((int)v.X, (int)v.Y, (int)v.Z); }
            if (type == typeof(Vector2)) { var v = Vec2(token); return new Vector2(v.X, v.Y); }
            if (type == typeof(Float2)) { var v = Vec2(token); return new Float2(v.X, v.Y); }
            if (type == typeof(Int2)) { var v = Vec2(token); return new Int2((int)v.X, (int)v.Y); }
            if (type == typeof(Vector4)) { var v = Vec4(token); return new Vector4(v.X, v.Y, v.Z, v.W); }
            if (type == typeof(Float4)) { var v = Vec4(token); return new Float4(v.X, v.Y, v.Z, v.W); }
            if (type == typeof(Quaternion)) return Quat(token);
            if (type == typeof(Color)) return ColorFromJson(token);
            if (type == typeof(Color32)) { var c = ColorFromJson(token); return new Color32((byte)(c.R * 255), (byte)(c.G * 255), (byte)(c.B * 255), (byte)(c.A * 255)); }
            if (type == typeof(Transform)) return TransformFromJson(token);
            if (type == typeof(BoundingBox))
            {
                if (token is JObject o && o["center"] != null && o["size"] != null)
                {
                    var center = Vec3(o["center"]);
                    var size = Vec3(o["size"]);
                    return new BoundingBox(center - size * 0.5f, center + size * 0.5f);
                }
                var min = Vec3(token["minimum"]);
                var max = Vec3(token["maximum"]);
                return new BoundingBox(min, max);
            }
            if (type == typeof(BoundingSphere))
                return new BoundingSphere(Vec3(token["center"]), token["radius"]?.Value<float>() ?? 0);
            if (type == typeof(Ray))
                return new Ray(Vec3(token["origin"]), Vec3(token["direction"]));
            if (type == typeof(Matrix))
            {
                var arr = token as JArray ?? throw new McpException("Expected array of 16 numbers for Matrix.");
                if (arr.Count != 16) throw new McpException("Matrix array must have 16 elements (row-major).");
                var m = new Matrix();
                m.M11 = arr[0].Value<float>(); m.M12 = arr[1].Value<float>(); m.M13 = arr[2].Value<float>(); m.M14 = arr[3].Value<float>();
                m.M21 = arr[4].Value<float>(); m.M22 = arr[5].Value<float>(); m.M23 = arr[6].Value<float>(); m.M24 = arr[7].Value<float>();
                m.M31 = arr[8].Value<float>(); m.M32 = arr[9].Value<float>(); m.M33 = arr[10].Value<float>(); m.M34 = arr[11].Value<float>();
                m.M41 = arr[12].Value<float>(); m.M42 = arr[13].Value<float>(); m.M43 = arr[14].Value<float>(); m.M44 = arr[15].Value<float>();
                return m;
            }
            if (type == typeof(SceneReference))
                return new SceneReference(ResolveAssetGuid(token));
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(JsonAssetReference<>))
            {
                var asset = LoadAsset(token, typeof(JsonAsset));
                return Activator.CreateInstance(type, asset);
            }
            if (typeof(Asset).IsAssignableFrom(type))
                return LoadAsset(token, type);
            if (typeof(Actor).IsAssignableFrom(type))
                return ActorResolver.Resolve(token);
            if (typeof(Script).IsAssignableFrom(type))
            {
                var id = Guid.Parse(token.Value<string>());
                var script = FlaxEngine.Object.TryFind<Script>(ref id);
                if (script == null) throw new McpException($"Script not found: {id}");
                return script;
            }
            if (type.IsArray)
            {
                var arr = token as JArray ?? throw new McpException($"Expected array for {type.Name}");
                var elemType = type.GetElementType();
                var result = Array.CreateInstance(elemType, arr.Count);
                for (int i = 0; i < arr.Count; i++)
                    result.SetValue(FromJson(arr[i], elemType), i);
                return result;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var arr = token as JArray ?? throw new McpException($"Expected array for {type.Name}");
                var elemType = type.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(type);
                foreach (var item in arr)
                    list.Add(FromJson(item, elemType));
                return list;
            }
            if (type == typeof(bool)) return token.Value<bool>();
            if (type == typeof(float)) return token.Value<float>();
            if (type == typeof(double)) return token.Value<double>();
            if (type == typeof(int)) return token.Value<int>();
            if (type == typeof(long)) return token.Value<long>();
            if (type == typeof(uint)) return token.Value<uint>();
            if (type == typeof(byte)) return token.Value<byte>();
            if (type == typeof(short)) return token.Value<short>();
            if (type == typeof(Tag))
            {
                var name = token.Value<string>();
                var settings = FlaxEditor.Content.Settings.GameSettings.Load();
                var tags = settings?.LayersAndTags != null
                    ? JObject.Parse(settings.LayersAndTags.Data)["Tags"] as JArray
                    : null;
                if (tags != null)
                {
                    for (int i = 0; i < tags.Count; i++)
                    {
                        if (string.Equals(tags[i].Value<string>(), name, StringComparison.OrdinalIgnoreCase))
                            return new Tag((uint)i);
                    }
                }
                throw new McpException($"Unknown tag '{name}' (not present in the project Tags list).");
            }
            // Engine structs constructible from a string.
            if (type.IsValueType && token.Type == JTokenType.String)
            {
                var ctor = type.GetConstructor(new[] { typeof(string) });
                if (ctor != null)
                    return ctor.Invoke(new object[] { token.Value<string>() });
            }
            var raw = token.Type == JTokenType.String ? token.Value<string>() : token.ToString();
            return Convert.ChangeType(raw, type);
        }

        /// <summary>Typed conversion helper.</summary>
        public static T FromJson<T>(JToken token)
        {
            return (T)FromJson(token, typeof(T));
        }

        /// <summary>Reads a Vector3 from {x,y,z} or [x,y,z].</summary>
        public static Vector3 Vec3(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return Vector3.Zero;
            if (token is JArray arr)
                return new Vector3(arr.Count > 0 ? arr[0].Value<float>() : 0, arr.Count > 1 ? arr[1].Value<float>() : 0, arr.Count > 2 ? arr[2].Value<float>() : 0);
            return new Vector3(Comp(token, "x"), Comp(token, "y"), Comp(token, "z"));
        }

        /// <summary>Reads a Vector2 from {x,y} or [x,y].</summary>
        public static Vector2 Vec2(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return Vector2.Zero;
            if (token is JArray arr)
                return new Vector2(arr.Count > 0 ? arr[0].Value<float>() : 0, arr.Count > 1 ? arr[1].Value<float>() : 0);
            return new Vector2(Comp(token, "x"), Comp(token, "y"));
        }

        /// <summary>Reads a Vector4 from {x,y,z,w} or [x,y,z,w].</summary>
        public static Vector4 Vec4(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return Vector4.Zero;
            if (token is JArray arr)
                return new Vector4(arr.Count > 0 ? arr[0].Value<float>() : 0, arr.Count > 1 ? arr[1].Value<float>() : 0, arr.Count > 2 ? arr[2].Value<float>() : 0, arr.Count > 3 ? arr[3].Value<float>() : 0);
            return new Vector4(Comp(token, "x"), Comp(token, "y"), Comp(token, "z"), Comp(token, "w"));
        }

        /// <summary>Reads a quaternion from {x,y,z,w} or [x,y,z,w].</summary>
        public static Quaternion Quat(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return Quaternion.Identity;
            var v = Vec4(token);
            return new Quaternion(v.X, v.Y, v.Z, v.W);
        }

        /// <summary>Reads euler angles (degrees) from {x,y,z} or [x,y,z] and builds a quaternion.</summary>
        public static Quaternion Euler(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return Quaternion.Identity;
            var v = Vec3(token);
            return Quaternion.Euler(v.X, v.Y, v.Z);
        }

        private static Color ColorFromJson(JToken token)
        {
            if (token is JArray arr)
            {
                return new Color(
                    arr.Count > 0 ? arr[0].Value<float>() : 0,
                    arr.Count > 1 ? arr[1].Value<float>() : 0,
                    arr.Count > 2 ? arr[2].Value<float>() : 0,
                    arr.Count > 3 ? arr[3].Value<float>() : 1);
            }
            float r = Comp(token, "r"), g = Comp(token, "g"), b = Comp(token, "b");
            float a = token["a"] != null ? token["a"].Value<float>() : 1f;
            return new Color(r, g, b, a);
        }

        private static Transform TransformFromJson(JToken token)
        {
            var t = Transform.Identity;
            if (token["position"] != null) t.Translation = Vec3(token["position"]);
            if (token["orientation"] != null) t.Orientation = Quat(token["orientation"]);
            else if (token["rotation"] != null) t.Orientation = Euler(token["rotation"]);
            if (token["scale"] != null) t.Scale = Vec3(token["scale"]);
            return t;
        }

        private static float Comp(JToken token, string name)
        {
            var v = token[name] ?? token[char.ToUpperInvariant(name[0]).ToString()];
            return v?.Value<float>() ?? 0f;
        }

        /// <summary>Resolves an asset GUID from a token that is a GUID string or an asset path.</summary>
        public static Guid ResolveAssetGuid(JToken token)
        {
            var s = token.Type == JTokenType.Object ? (token["id"] ?? token["path"])?.Value<string>() : token.Value<string>();
            if (string.IsNullOrEmpty(s))
                throw new McpException("Expected asset id or path.");
            if (Guid.TryParse(s, out var id))
                return id;
            var path = NormalizePath(s);
            if (Content.GetAssetInfo(path, out var info))
                return info.ID;
            // File may exist on disk but not yet be registered (e.g. saved virtual asset): refresh content once.
            if (System.IO.File.Exists(path))
            {
                var db = FlaxEditor.Editor.Instance?.ContentDatabase;
                if (db != null)
                {
                    db.Rebuild(true);
                    if (Content.GetAssetInfo(path, out info))
                        return info.ID;
                }
            }
            // Relative paths may point into the engine content folder (e.g. Editor/Primitives/Cube.flax).
            if (StringUtils.IsRelative(s))
            {
                var enginePath = StringUtils.NormalizePath(StringUtils.CombinePaths(Globals.EngineContentFolder, s));
                if (Content.GetAssetInfo(enginePath, out var engineInfo))
                    return engineInfo.ID;
            }
            throw new McpException($"Asset not found: '{s}'");
        }

        /// <summary>Loads an asset from a GUID or path token.</summary>
        public static Asset LoadAsset(JToken token, Type type)
        {
            Asset asset = null;
            var s = token.Type == JTokenType.Object ? (token["id"] ?? token["path"])?.Value<string>() : token.Value<string>();
            if (!string.IsNullOrEmpty(s) && !Guid.TryParse(s, out _) && System.IO.File.Exists(NormalizePath(s)))
            {
                // Direct path load works even when the content database has not registered the file yet.
                asset = Content.Load(NormalizePath(s), 10000);
            }
            if (asset == null)
            {
                var id = ResolveAssetGuid(token);
                asset = Content.Load(id, 10000);
            }
            if (asset == null)
                throw new McpException($"Failed to load asset '{s}'");
            if (!type.IsInstanceOfType(asset))
                throw new McpException($"Asset {asset.ID} is '{asset.TypeName}', expected '{type.Name}'");
            return asset;
        }

        /// <summary>Normalizes a project-relative or absolute path to an absolute Flax-style path.</summary>
        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            path = path.Replace('\\', '/');
            if (StringUtils.IsRelative(path))
                path = StringUtils.CombinePaths(Globals.ProjectFolder, path);
            return StringUtils.NormalizePath(path);
        }

        // ---- JObject access helpers ----

        /// <summary>Gets a string property.</summary>
        public static string Str(JObject o, string key, string def = null) => o[key]?.Value<string>() ?? def;

        /// <summary>Gets a bool property.</summary>
        public static bool Bool(JObject o, string key, bool def = false) => o[key]?.Value<bool>() ?? def;

        /// <summary>Gets an int property.</summary>
        public static int Int(JObject o, string key, int def = 0) => o[key]?.Value<int>() ?? def;

        /// <summary>Gets a float property.</summary>
        public static float Float(JObject o, string key, float def = 0) => o[key]?.Value<float>() ?? def;

        /// <summary>Gets a Guid property (throws on invalid format).</summary>
        public static Guid? GuidOpt(JObject o, string key)
        {
            var s = Str(o, key);
            if (string.IsNullOrEmpty(s)) return null;
            if (Guid.TryParse(s, out var id)) return id;
            throw new McpException($"Invalid GUID for '{key}': '{s}'");
        }
    }
}