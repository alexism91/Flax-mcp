using System;
using System.Text;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Resolves actors from GUID strings, names or hierarchy paths ("Scene/Parent/Child").
    /// </summary>
    public static class ActorResolver
    {
        /// <summary>Resolves an actor from a JSON token (string guid/name/path, or object with id/name/path).</summary>
        public static Actor Resolve(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return null;
            string s;
            if (token.Type == JTokenType.Object)
                s = (token["id"] ?? token["path"] ?? token["name"])?.Value<string>();
            else
                s = token.Value<string>();
            if (string.IsNullOrEmpty(s))
                throw new McpException("Empty actor reference.");
            return Resolve(s);
        }

        /// <summary>Resolves an actor by GUID, name or hierarchy path. Throws McpException if not found.</summary>
        public static Actor Resolve(string s)
        {
            if (Guid.TryParse(s, out var id))
            {
                var actor = Level.FindActor(id);
                if (actor == null)
                    throw new McpException($"Actor not found: {id}");
                return actor;
            }
            if (s.Contains("/"))
            {
                var byPath = FindByPath(s);
                if (byPath != null)
                    return byPath;
            }
            var byName = Level.FindActor(s);
            if (byName == null)
                throw new McpException($"Actor not found: '{s}' (use a GUID, an exact name or a hierarchy path)");
            return byName;
        }

        /// <summary>Finds an actor by hierarchy path, optionally starting with the scene name.</summary>
        public static Actor FindByPath(string path)
        {
            var parts = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            foreach (var scene in Level.Scenes)
            {
                int i = 0;
                if (string.Equals(parts[0], scene.Name, StringComparison.OrdinalIgnoreCase))
                    i = 1;
                Actor current = scene;
                for (; i < parts.Length; i++)
                {
                    current = current.GetChild(parts[i]);
                    if (current == null) break;
                }
                if (current != null && current != scene)
                    return current;
            }
            return null;
        }

        /// <summary>Builds the hierarchy path of an actor ("Scene/Parent/.../Name").</summary>
        public static string PathOf(Actor actor)
        {
            if (actor == null) return null;
            var sb = new StringBuilder(actor.Name);
            var parent = actor.Parent;
            int guard = 0;
            while (parent != null && guard++ < 64)
            {
                sb.Insert(0, parent.Name + "/");
                parent = parent.Parent;
            }
            return sb.ToString();
        }

        /// <summary>Resolves a scene by GUID, asset path or name.</summary>
        public static Scene ResolveScene(string s)
        {
            if (string.IsNullOrEmpty(s))
                throw new McpException("Empty scene reference.");
            if (Guid.TryParse(s, out var id))
            {
                var scene = Level.FindScene(id);
                if (scene == null)
                    throw new McpException($"Scene not loaded: {id}");
                return scene;
            }
            foreach (var scene in Level.Scenes)
            {
                if (string.Equals(scene.Name, s, StringComparison.OrdinalIgnoreCase))
                    return scene;
                var path = scene.Path;
                if (!string.IsNullOrEmpty(path) && string.Equals(JsonHelper.NormalizePath(path), JsonHelper.NormalizePath(s), StringComparison.OrdinalIgnoreCase))
                    return scene;
            }
            throw new McpException($"Scene not found: '{s}'");
        }
    }
}