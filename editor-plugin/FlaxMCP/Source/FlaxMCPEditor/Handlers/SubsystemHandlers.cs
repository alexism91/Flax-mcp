using System;
using System.Linq;
using FlaxEditor;
using FlaxEditor.Content.Settings;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Curated commands for input, audio, animation, particles, settings, visual scripts and environment probes.
    /// </summary>
    public static class SubsystemHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("input.get_axis", GetAxis);
            bridge.Register("input.get_action", GetAction);
            bridge.Register("input.get_key", GetKey);
            bridge.Register("input.get_mouse_button", GetMouseButton);
            bridge.Register("input.mouse_position", MousePosition);
            bridge.Register("audio.play", AudioPlay);
            bridge.Register("audio.stop", AudioStop);
            bridge.Register("audio.pause", AudioPause);
            bridge.Register("animation.play_slot", AnimationPlaySlot);
            bridge.Register("animation.stop_slot", AnimationStopSlot);
            bridge.Register("animation.set_parameter", AnimationSetParameter);
            bridge.Register("particles.play", ParticlesPlay);
            bridge.Register("particles.stop", ParticlesStop);
            bridge.Register("particles.pause", ParticlesPause);
            bridge.Register("particles.reset", ParticlesReset);
            bridge.Register("particles.set_parameter", ParticlesSetParameter);
            bridge.Register("settings.get", SettingsGet);
            bridge.Register("settings.apply", SettingsApply);
            bridge.Register("viscript.create", VisualScriptCreate);
            bridge.Register("env.bake_probe", EnvBakeProbe);
        }

        // ---- Input ----

        private static object GetAxis(JObject args)
        {
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing axis 'name'.");
            float value = JsonHelper.Bool(args, "raw") ? Input.GetAxisRaw(name) : Input.GetAxis(name);
            return new { name, value };
        }

        private static object GetAction(JObject args)
        {
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing action 'name'.");
            return new JObject
            {
                ["name"] = name,
                ["pressed"] = Input.GetAction(name),
                ["state"] = JsonHelper.ToJson(Input.GetActionState(name)),
            };
        }

        private static object GetKey(JObject args)
        {
            var keyName = JsonHelper.Str(args, "key");
            if (string.Equals(keyName, "space", StringComparison.OrdinalIgnoreCase))
                keyName = "Spacebar";
            var key = (KeyboardKeys)Enum.Parse(typeof(KeyboardKeys), keyName, true);
            var mode = JsonHelper.Str(args, "mode", "down");
            bool value = mode.ToLowerInvariant() switch
            {
                "up" => Input.GetKeyUp(key),
                "pressed" => Input.GetKeyDown(key),
                _ => Input.GetKey(key),
            };
            return new { key = key.ToString(), mode, value };
        }

        private static object GetMouseButton(JObject args)
        {
            var button = (MouseButton)Enum.Parse(typeof(MouseButton), JsonHelper.Str(args, "button", "Left"), true);
            var mode = JsonHelper.Str(args, "mode", "down");
            bool value = mode.ToLowerInvariant() switch
            {
                "up" => Input.GetMouseButtonUp(button),
                "pressed" => Input.GetMouseButtonDown(button),
                _ => Input.GetMouseButton(button),
            };
            return new { button = button.ToString(), mode, value };
        }

        private static object MousePosition(JObject args)
        {
            return new JObject
            {
                ["position"] = JsonHelper.ToJson(Input.MousePosition),
                ["screenPosition"] = JsonHelper.ToJson(Input.MouseScreenPosition),
                ["delta"] = JsonHelper.ToJson(Input.MousePositionDelta),
                ["scrollDelta"] = Input.MouseScrollDelta,
            };
        }

        // ---- Audio ----

        private static AudioSource ResolveAudioSource(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var source = actor as AudioSource ?? actor.GetChild<AudioSource>();
            if (source == null) throw new McpException($"Actor '{actor.Name}' has no AudioSource.");
            return source;
        }

        private static object AudioPlay(JObject args)
        {
            var source = ResolveAudioSource(args);
            var clipToken = args["clip"];
            if (clipToken != null)
                source.Clip = JsonHelper.LoadAsset(clipToken, typeof(AudioClip)) as AudioClip;
            if (args["volume"] != null) source.Volume = JsonHelper.Float(args, "volume");
            if (args["loop"] != null) source.IsLooping = JsonHelper.Bool(args, "loop");
            if (args["pitch"] != null) source.Pitch = JsonHelper.Float(args, "pitch");
            source.Play();
            return new { playing = true, state = source.State.ToString() };
        }

        private static object AudioStop(JObject args)
        {
            ResolveAudioSource(args).Stop();
            return new { stopped = true };
        }

        private static object AudioPause(JObject args)
        {
            ResolveAudioSource(args).Pause();
            return new { paused = true };
        }

        // ---- Animation ----

        private static AnimatedModel ResolveAnimatedModel(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var model = actor as AnimatedModel ?? actor.GetChild<AnimatedModel>();
            if (model == null) throw new McpException($"Actor '{actor.Name}' has no AnimatedModel.");
            return model;
        }

        private static object AnimationPlaySlot(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var animToken = args["animation"];
            if (animToken == null) throw new McpException("Missing 'animation' (asset path or GUID).");
            var anim = JsonHelper.LoadAsset(animToken, typeof(Animation)) as Animation;
            var slot = JsonHelper.Str(args, "slot", "Slot");
            float speed = JsonHelper.Float(args, "speed", 1.0f);
            float blendIn = JsonHelper.Float(args, "blendIn", 0.2f);
            float blendOut = JsonHelper.Float(args, "blendOut", 0.2f);
            int loops = JsonHelper.Int(args, "loops", 1);
            model.PlaySlotAnimation(slot, anim, speed, blendIn, blendOut, loops);
            return new { playing = true, slot, animation = anim.Path };
        }

        private static object AnimationStopSlot(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var animToken = args["animation"];
            if (animToken != null)
            {
                var anim = JsonHelper.LoadAsset(animToken, typeof(Animation)) as Animation;
                model.StopSlotAnimation(JsonHelper.Str(args, "slot", "Slot"), anim);
            }
            else
            {
                model.StopSlotAnimation();
            }
            return new { stopped = true };
        }

        private static object AnimationSetParameter(JObject args)
        {
            var model = ResolveAnimatedModel(args);
            var name = JsonHelper.Str(args, "name");
            if (string.IsNullOrEmpty(name)) throw new McpException("Missing parameter 'name'.");
            var current = model.GetParameterValue(name);
            var value = args["value"];
            object converted = current != null ? JsonHelper.FromJson(value, current.GetType()) : value?.ToObject<object>();
            model.SetParameterValue(name, converted);
            return new JObject { ["name"] = name, ["value"] = JsonHelper.ToJson(model.GetParameterValue(name)) };
        }

        // ---- Particles ----

        private static ParticleEffect ResolveParticleEffect(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var effect = actor as ParticleEffect ?? actor.GetChild<ParticleEffect>();
            if (effect == null) throw new McpException($"Actor '{actor.Name}' has no ParticleEffect.");
            return effect;
        }

        private static object ParticlesPlay(JObject args)
        {
            ResolveParticleEffect(args).Play();
            return new { playing = true };
        }

        private static object ParticlesStop(JObject args)
        {
            ResolveParticleEffect(args).Stop();
            return new { stopped = true };
        }

        private static object ParticlesPause(JObject args)
        {
            ResolveParticleEffect(args).Pause();
            return new { paused = true };
        }

        private static object ParticlesReset(JObject args)
        {
            ResolveParticleEffect(args).ResetSimulation();
            return new { reset = true };
        }

        private static object ParticlesSetParameter(JObject args)
        {
            var effect = ResolveParticleEffect(args);
            var track = JsonHelper.Str(args, "track");
            var name = JsonHelper.Str(args, "name");
            // An empty track name is valid: tracks of particle systems created from code have no name.
            if (track == null || string.IsNullOrEmpty(name))
                throw new McpException("Missing 'track' (emitter track name) or 'name' (parameter name).");
            // The engine ignores unknown parameters (it only logs a failed check).
            if (effect.GetParameter(track, name) == null)
            {
                var available = string.Join(", ", (effect.Parameters ?? Array.Empty<ParticleEffectParameter>()).Select(p => $"{p.TrackName}/{p.Name}"));
                throw new McpException($"Particle effect '{effect.Name}' has no parameter '{name}' on track '{track}'. Available (track/name): {(available.Length > 0 ? available : "none")}.");
            }
            var current = effect.GetParameterValue(track, name);
            var value = args["value"];
            object converted = current != null ? JsonHelper.FromJson(value, current.GetType()) : value?.ToObject<object>();
            effect.SetParameterValue(track, name, converted);
            return new JObject { ["track"] = track, ["name"] = name, ["value"] = JsonHelper.ToJson(effect.GetParameterValue(track, name)) };
        }

        // ---- Settings ----

        private static object SettingsGet(JObject args)
        {
            var name = JsonHelper.Str(args, "name");
            var settings = GameSettings.Load();
            if (string.IsNullOrEmpty(name))
                return JsonHelper.ToJson(settings);
            // Find the JsonAsset field matching the settings category (Physics, Graphics, Input, Time, ...).
            var field = typeof(GameSettings).GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase);
            if (field == null || field.FieldType != typeof(JsonAsset))
                throw new McpException($"Unknown settings category '{name}'. Examples: Physics, Graphics, Input, Time, Audio, Navigation, Network, Streaming, LayersAndTags, Localization, WindowsPlatform.");
            var asset = field.GetValue(settings) as JsonAsset;
            if (asset == null)
                return new JObject { ["name"] = name, ["data"] = null };
            var data = asset.Data;
            return new JObject
            {
                ["name"] = name,
                ["path"] = asset.Path,
                ["data"] = string.IsNullOrEmpty(data) ? null : JObject.Parse(data),
            };
        }

        private static object SettingsApply(JObject args)
        {
            GameSettings.Apply();
            return new { applied = true };
        }

        // ---- Visual Script ----

        private static object VisualScriptCreate(JObject args)
        {
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path)) throw new McpException("Missing 'path' (e.g. Content/Scripts/MyVisualScript.flax).");
            path = JsonHelper.NormalizePath(path);
            var baseTypename = JsonHelper.Str(args, "baseTypename", "FlaxEngine.Script");
            // The engine bool is unreliable (false even on success); verify on disk instead.
            Editor.CreateVisualScript(path, baseTypename);
            if (!System.IO.File.Exists(path))
                throw new McpException("Visual script creation failed (no file written).");
            if (!Content.GetAssetInfo(path, out var info))
            {
                Editor.Instance.ContentDatabase.Rebuild(true);
                Content.GetAssetInfo(path, out info);
            }
            return new { path, id = info.ID.ToString(), baseTypename };
        }

        // ---- Environment ----

        private static object EnvBakeProbe(JObject args)
        {
            var token = args["actorId"] ?? args["id"];
            if (token == null) throw new McpException("Missing 'actorId'.");
            var actor = ActorResolver.Resolve(token);
            var probe = actor as EnvironmentProbe ?? actor.GetChild<EnvironmentProbe>();
            if (probe == null) throw new McpException($"Actor '{actor.Name}' has no EnvironmentProbe.");
            probe.Bake(JsonHelper.Float(args, "timeout", 10000));
            return new { baked = true };
        }
    }
}