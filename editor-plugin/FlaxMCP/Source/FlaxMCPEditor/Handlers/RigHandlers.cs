using System;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Rig/skeleton, blend shapes, animation graph parameters and scene animation playback.
    /// </summary>
    public static class RigHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("rig.get_bones", GetBones);
            bridge.Register("rig.get_bone_transform", GetBoneTransform);
            bridge.Register("rig.set_bone_transform", SetBoneTransform);
            bridge.Register("rig.set_master_pose", SetMasterPose);
            bridge.Register("animation.get_blend_shapes", GetBlendShapes);
            bridge.Register("animation.set_blend_shape", SetBlendShape);
            bridge.Register("animation.get_parameters", GetAnimParameters);
            bridge.Register("animation.get_info", GetAnimInfo);
            bridge.Register("animation.reset", ResetAnimation);
            bridge.Register("scene_animation.play", SceneAnimPlay);
            bridge.Register("scene_animation.pause", SceneAnimPause);
            bridge.Register("scene_animation.stop", SceneAnimStop);
        }

        private static AnimatedModel ResolveAnimatedModel(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var model = actor as AnimatedModel ?? actor.GetChild<AnimatedModel>();
            if (model == null) throw new McpException($"Actor '{actor.Name}' has no AnimatedModel.");
            return model;
        }

        private static object GetBones(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var skinned = model.SkinnedModel;
            if (skinned == null) throw new McpException("AnimatedModel has no SkinnedModel asset.");
            return new JObject
            {
                ["nodes"] = JsonHelper.ToJson(skinned.Nodes),
                ["bones"] = JsonHelper.ToJson(skinned.Bones),
                ["blendShapes"] = new JArray(skinned.BlendShapes ?? Array.Empty<string>()),
            };
        }

        private static object GetBoneTransform(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            bool world = JsonHelper.Bool(args, "world");
            var bone = args["bone"];
            if (bone == null) throw new McpException("Missing 'bone' (name or node index).");
            Matrix matrix;
            if (bone.Type == JTokenType.Integer)
                model.GetNodeTransformation(bone.Value<int>(), out matrix, world);
            else
                model.GetNodeTransformation(bone.Value<string>(), out matrix, world);
            return new JObject { ["bone"] = bone.ToString(), ["world"] = world, ["transform"] = JsonHelper.ToJson(matrix) };
        }

        private static object SetBoneTransform(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            bool world = JsonHelper.Bool(args, "world");
            var matrix = JsonHelper.FromJson<Matrix>(args["transform"]);
            var bone = args["bone"];
            if (bone == null) throw new McpException("Missing 'bone' (name or node index).");
            if (bone.Type == JTokenType.Integer)
                model.SetNodeTransformation(bone.Value<int>(), matrix, world);
            else
                model.SetNodeTransformation(bone.Value<string>(), matrix, world);
            return new { applied = true };
        }

        private static object SetMasterPose(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var masterToken = args["masterActorId"];
            if (masterToken == null) throw new McpException("Missing 'masterActorId'.");
            var masterActor = ActorResolver.Resolve(masterToken);
            var master = masterActor as AnimatedModel ?? masterActor.GetChild<AnimatedModel>();
            if (master == null) throw new McpException($"Master actor '{masterActor.Name}' has no AnimatedModel.");
            model.SetMasterPoseModel(master);
            return new { masterPose = master.ID.ToString() };
        }

        private static object GetBlendShapes(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var skinned = model.SkinnedModel;
            var arr = new JArray();
            if (skinned?.BlendShapes != null)
            {
                foreach (var name in skinned.BlendShapes)
                    arr.Add(new JObject { ["name"] = name, ["weight"] = model.GetBlendShapeWeight(name) });
            }
            return arr;
        }

        private static object SetBlendShape(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing blend shape 'name'.");
            model.SetBlendShapeWeight(name, JsonHelper.Float(args, "weight"));
            return new { name, weight = model.GetBlendShapeWeight(name) };
        }

        private static object GetAnimParameters(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            return new JObject
            {
                ["parameters"] = JsonHelper.ToJson(model.Parameters),
                ["animationGraph"] = model.AnimationGraph != null ? model.AnimationGraph.Path : null,
            };
        }

        private static object GetAnimInfo(JObject args)
        {
            var token = args["animation"] ?? args["path"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'animation' (asset path or GUID).");
            var anim = JsonHelper.LoadAsset(token, typeof(Animation)) as Animation;
            return new JObject
            {
                ["path"] = anim.Path,
                ["duration"] = anim.Duration,
                ["length"] = anim.Length,
                ["framesPerSecond"] = anim.FramesPerSecond,
            };
        }

        private static object ResetAnimation(JObject args)
        {
            ResolveAnimatedModel(args).ResetAnimation();
            return new { reset = true };
        }

        private static SceneAnimationPlayer ResolvePlayer(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var player = actor as SceneAnimationPlayer ?? actor.GetChild<SceneAnimationPlayer>();
            if (player == null) throw new McpException($"Actor '{actor.Name}' has no SceneAnimationPlayer.");
            return player;
        }

        private static object SceneAnimPlay(JObject args)
        {
            var player = ResolvePlayer(args);
            if (args["speed"] != null) player.Speed = JsonHelper.Float(args, "speed");
            if (args["loop"] != null) player.Loop = JsonHelper.Bool(args, "loop");
            player.Play();
            return new { playing = player.IsPlaying };
        }

        private static object SceneAnimPause(JObject args)
        {
            ResolvePlayer(args).Pause();
            return new { paused = true };
        }

        private static object SceneAnimStop(JObject args)
        {
            ResolvePlayer(args).Stop();
            return new { stopped = true };
        }
    }
}