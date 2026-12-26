using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FlaxEditor;
using FlaxEngine;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Resolves actor and script types by name across engine and game assemblies.
    /// </summary>
    public static class TypeCache
    {
        private static readonly object Lock = new object();
        private static Dictionary<string, Type> _actorTypes;
        private static Dictionary<string, Type> _scriptTypes;
        private static Dictionary<string, Type> _allTypes;
        private static List<Type> _scriptTypesList;

        /// <summary>Invalidates cached types (after hot-reload).</summary>
        public static void Invalidate()
        {
            lock (Lock)
            {
                _actorTypes = null;
                _scriptTypes = null;
                _allTypes = null;
                _scriptTypesList = null;
            }
        }

        private static void Build()
        {
            var actors = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            var scripts = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            var all = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            var scriptList = new List<Type>();
            var engineAssembly = typeof(Actor).Assembly;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                catch { continue; }

                bool isEngine = asm == engineAssembly;
                foreach (var t in types)
                {
                    if (t == null || (!t.IsPublic && !t.IsNestedPublic)) continue;
                    if (!all.ContainsKey(t.Name))
                        all[t.Name] = t;
                    all[t.FullName] = t;
                    if (!t.IsClass || t.IsAbstract) continue;
                    if (typeof(Actor).IsAssignableFrom(t))
                        Add(actors, t, isEngine);
                    if (typeof(Script).IsAssignableFrom(t))
                    {
                        Add(scripts, t, isEngine);
                        if (!isEngine) scriptList.Add(t);
                    }
                }
            }

            _actorTypes = actors;
            _scriptTypes = scripts;
            _allTypes = all;
            _scriptTypesList = scriptList.OrderBy(t => t.FullName).ToList();
        }

        private static void Add(Dictionary<string, Type> map, Type t, bool isEngine)
        {
            // Prefer game types over engine types when names collide.
            if (!map.ContainsKey(t.Name) || (isEngine == false && map[t.Name].Assembly == typeof(Actor).Assembly))
                map[t.Name] = t;
            map[t.FullName] = t;
        }

        private static void Ensure()
        {
            lock (Lock)
            {
                if (_actorTypes == null)
                    Build();
            }
        }

        /// <summary>Finds an actor type by short or full name (case-insensitive).</summary>
        public static Type FindActorType(string name)
        {
            Ensure();
            lock (Lock)
            {
                if (_actorTypes.TryGetValue(name, out var t)) return t;
            }
            return null;
        }

        /// <summary>Finds a script type by short or full name, including freshly compiled game scripts.</summary>
        public static Type FindScriptType(string name)
        {
            var t = ScriptsBuilder.FindScript(name);
            if (t != null) return t;
            Ensure();
            lock (Lock)
            {
                if (_scriptTypes.TryGetValue(name, out var st)) return st;
            }
            return null;
        }

        /// <summary>Finds an actor or script type by name.</summary>
        public static Type FindActorOrScriptType(string name)
        {
            return FindScriptType(name) ?? FindActorType(name);
        }

        /// <summary>All game script types currently loaded.</summary>
        public static IReadOnlyList<Type> ScriptTypes
        {
            get
            {
                Ensure();
                lock (Lock)
                {
                    return _scriptTypesList;
                }
            }
        }

        /// <summary>Finds any public type (class, struct, enum, interface) by short or full name.</summary>
        public static Type FindAnyType(string name)
        {
            Ensure();
            lock (Lock)
            {
                if (_allTypes.TryGetValue(name, out var t)) return t;
            }
            return null;
        }

        /// <summary>All public types currently loaded (engine + game + plugins).</summary>
        public static IEnumerable<Type> AllTypes
        {
            get
            {
                Ensure();
                lock (Lock)
                {
                    return _allTypes.Values.ToArray();
                }
            }
        }
    }
}