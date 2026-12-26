using System;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Physics queries and rigid body commands.
    /// </summary>
    public static class PhysicsHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("physics.raycast", Raycast);
            bridge.Register("physics.overlap_sphere", OverlapSphere);
            bridge.Register("physics.set_gravity", SetGravity);
            bridge.Register("physics.add_force", AddForce);
            bridge.Register("physics.add_torque", AddTorque);
        }

        private static object Raycast(JObject args)
        {
            var origin = JsonHelper.Vec3(args["origin"]);
            var direction = JsonHelper.Vec3(args["direction"]);
            float maxDistance = JsonHelper.Float(args, "maxDistance", 10000);
            uint layerMask = args["layerMask"]?.Value<uint>() ?? uint.MaxValue;
            bool hitTriggers = JsonHelper.Bool(args, "hitTriggers", true);
            bool result = Physics.RayCast(origin, direction, out var hit, maxDistance, layerMask, hitTriggers);
            return new JObject
            {
                ["hit"] = result,
                ["point"] = JsonHelper.ToJson(hit.Point),
                ["normal"] = JsonHelper.ToJson(hit.Normal),
                ["distance"] = hit.Distance,
                ["collider"] = hit.Collider != null ? JsonHelper.ActorJson(hit.Collider) : null,
            };
        }

        private static object OverlapSphere(JObject args)
        {
            var center = JsonHelper.Vec3(args["center"]);
            float radius = JsonHelper.Float(args, "radius", 100);
            uint layerMask = args["layerMask"]?.Value<uint>() ?? uint.MaxValue;
            bool hitTriggers = JsonHelper.Bool(args, "hitTriggers", true);
            Physics.OverlapSphere(center, radius, out Collider[] results, layerMask, hitTriggers);
            var arr = new JArray();
            if (results != null)
            {
                foreach (var c in results)
                    arr.Add(JsonHelper.ActorJson(c));
            }
            return new JObject { ["colliders"] = arr, ["count"] = arr.Count };
        }

        private static object SetGravity(JObject args)
        {
            Physics.Gravity = JsonHelper.Vec3(args["gravity"]);
            return new { gravity = JsonHelper.ToJson(Physics.Gravity) };
        }

        private static RigidBody ResolveRigidBody(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var rb = actor as RigidBody ?? actor.GetChild<RigidBody>();
            if (rb == null) throw new McpException($"Actor '{actor.Name}' has no RigidBody.");
            return rb;
        }

        private static object AddForce(JObject args)
        {
            var rb = ResolveRigidBody(args);
            var force = JsonHelper.Vec3(args["force"]);
            var mode = (ForceMode)Enum.Parse(typeof(ForceMode), JsonHelper.Str(args, "mode", "Force"), true);
            rb.AddForce(force, mode);
            return new { applied = true };
        }

        private static object AddTorque(JObject args)
        {
            var rb = ResolveRigidBody(args);
            var torque = JsonHelper.Vec3(args["torque"]);
            var mode = (ForceMode)Enum.Parse(typeof(ForceMode), JsonHelper.Str(args, "mode", "Force"), true);
            rb.AddTorque(torque, mode);
            return new { applied = true };
        }
    }
}