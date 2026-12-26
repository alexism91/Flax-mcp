using System;
using FlaxEditor;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Component commands. In Flax, models/colliders/lights are child actors while scripts are components;
    /// both are addressed uniformly here.
    /// </summary>
    public static class ComponentHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("component.list", List);
            bridge.Register("component.add", Add);
            bridge.Register("component.remove", Remove);
            bridge.Register("component.set_property", SetProperty);
            bridge.Register("component.get_property", GetProperty);
        }

        private static Actor ResolveActor(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            return ActorResolver.Resolve(token);
        }

        private static object List(JObject args)
        {
            var actor = ResolveActor(args);
            var arr = new JArray();
            foreach (var child in actor.Children)
            {
                var o = JsonHelper.ActorJson(child);
                o["kind"] = "actor";
                arr.Add(o);
            }
            foreach (var script in actor.Scripts)
            {
                var o = (JObject)JsonHelper.ToJson(script);
                o["kind"] = "script";
                o["name"] = script.GetType().Name;
                arr.Add(o);
            }
            return new JObject { ["actor"] = JsonHelper.ActorJson(actor), ["components"] = arr };
        }

        private static object Add(JObject args)
        {
            var actor = ResolveActor(args);
            var typeName = JsonHelper.Str(args, "type");
            if (string.IsNullOrEmpty(typeName)) throw new McpException("Missing 'type' (actor or script type name).");
            var editor = Editor.Instance;
            FlaxEngine.Object component = null;

            var scriptType = TypeCache.FindScriptType(typeName);
            var actorType = scriptType == null ? TypeCache.FindActorType(typeName) : null;
            if (scriptType == null && actorType == null)
                throw new McpException($"Type '{typeName}' not found (must derive from Actor or Script).");

            editor.Undo.RecordAction(actor, "MCP: Add Component", () =>
            {
                if (scriptType != null)
                    component = actor.AddScript(scriptType);
                else
                    component = actor.AddChild(actorType);
            });
            if (component == null)
                throw new McpException($"Failed to add component '{typeName}'.");

            if (args["properties"] is JObject props)
            {
                foreach (var prop in props.Properties())
                    Reflect.Set(component, prop.Name, prop.Value);
            }
            if (actor.Scene != null)
                editor.Scene.MarkSceneEdited(actor.Scene);
            return JsonHelper.ToJson(component);
        }

        private static object Remove(JObject args)
        {
            var actor = ResolveActor(args);
            var component = Reflect.ResolveComponent(actor, args["component"] ?? args["componentId"] ?? args["type"]);
            if (ReferenceEquals(component, actor))
                throw new McpException("Cannot remove the actor itself; use actor.delete.");
            var id = ((FlaxEngine.Object)component).ID;
            FlaxEngine.Object.Destroy((FlaxEngine.Object)component);
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new { removed = id.ToString() };
        }

        private static object SetProperty(JObject args)
        {
            var actor = ResolveActor(args);
            var component = Reflect.ResolveComponent(actor, args["component"] ?? args["componentId"] ?? args["type"]);
            var property = JsonHelper.Str(args, "property");
            if (string.IsNullOrEmpty(property)) throw new McpException("Missing 'property'.");
            var value = args["value"];
            Editor.Instance.Undo.RecordAction(component, "MCP: Set " + property, () => Reflect.Set(component, property, value));
            if (actor.Scene != null)
                Editor.Instance.Scene.MarkSceneEdited(actor.Scene);
            return new JObject
            {
                ["component"] = JsonHelper.ToJson(component),
                ["property"] = property,
                ["value"] = Reflect.Get(component, property),
            };
        }

        private static object GetProperty(JObject args)
        {
            var actor = ResolveActor(args);
            var component = Reflect.ResolveComponent(actor, args["component"] ?? args["componentId"] ?? args["type"] ?? "actor");
            var property = JsonHelper.Str(args, "property");
            if (string.IsNullOrEmpty(property))
                return Reflect.ListProperties(component, JsonHelper.Bool(args, "includeValues"));
            return new JObject { ["property"] = property, ["value"] = Reflect.Get(component, property) };
        }
    }
}