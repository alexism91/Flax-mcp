using System;
using System.Linq;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Deep material manipulation: parameters, material info (domain/blend/shading), instances.
    /// </summary>
    public static class MaterialHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("material.list_parameters", ListParameters);
            bridge.Register("material.get_parameter", GetParameter);
            bridge.Register("material.get_info", GetInfo);
            bridge.Register("material.create_instance", CreateInstance);
        }

        private static MaterialBase ResolveMaterial(JObject args)
        {
            var token = args["material"] ?? args["path"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'material' (asset path or GUID).");
            return JsonHelper.LoadAsset(token, typeof(MaterialBase)) as MaterialBase;
        }

        private static object ListParameters(JObject args)
        {
            var material = ResolveMaterial(args);
            var arr = new JArray();
            foreach (var p in material.Parameters)
            {
                arr.Add(new JObject
                {
                    ["name"] = p.Name,
                    ["id"] = p.ParameterID.ToString(),
                    ["type"] = p.ParameterType.ToString(),
                    ["isPublic"] = p.IsPublic,
                    ["isOverride"] = p.IsOverride,
                    ["value"] = JsonHelper.ToJson(p.Value),
                });
            }
            return new JObject { ["material"] = material.Path, ["parameters"] = arr };
        }

        private static object GetParameter(JObject args)
        {
            var material = ResolveMaterial(args);
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing parameter 'name'.");
            var value = material.GetParameterValue(name);
            if (value == null) throw new McpException($"Parameter '{name}' not found. Use material.list_parameters.");
            return new JObject { ["name"] = name, ["value"] = JsonHelper.ToJson(value) };
        }

        private static object GetInfo(JObject args)
        {
            var material = ResolveMaterial(args);
            if (!(material is Material mat))
                throw new McpException("material.get_info applies to Material assets (not instances).");
            return JsonHelper.ToJson(mat.Info);
        }

        private static object CreateInstance(JObject args)
        {
            var baseToken = args["baseMaterial"] ?? args["material"];
            if (baseToken == null) throw new McpException("Missing 'baseMaterial' (asset path or GUID).");
            var baseMat = JsonHelper.LoadAsset(baseToken, typeof(MaterialBase)) as MaterialBase;
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path)) throw new McpException("Missing 'path' for the new instance asset.");
            path = JsonHelper.NormalizePath(path);
            if (System.IO.File.Exists(path)) throw new McpException($"File already exists: {path}");

            // Prefer the content proxy (handles asset registration); fall back to virtual asset + save.
            var db = Editor.Instance.ContentDatabase;
            var proxy = db.Proxy.FirstOrDefault(p => p.NewItemName == "Material Instance");
            bool created = false;
            if (proxy != null)
            {
                try
                {
                    proxy.Create(path, baseMat);
                    created = System.IO.File.Exists(path);
                }
                catch
                {
                    created = false;
                }
            }
            if (!created)
            {
                var instance = Content.CreateVirtualAsset<MaterialInstance>();
                instance.BaseMaterial = baseMat;
                if (!instance.Save(path))
                    throw new McpException("Failed to save material instance.");
            }
            db.RefreshFolder(db.Game.Content.Folder, true);
            Content.GetAssetInfo(path, out var info);
            return new { id = info.ID.ToString(), path, baseMaterial = baseMat.Path };
        }
    }
}