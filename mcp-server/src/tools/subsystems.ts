import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool, vec3 } from "./helpers.js";

const actorId = z.string().describe("Actor GUID, name or hierarchy path");

export function registerSubsystemTools(server: McpServer, client: FlaxClient): void {
  // Input
  simpleTool(server, client, "flax_input_axis", "input.get_axis",
    "Read an input axis value (e.g. Horizontal, Vertical, Mouse X). raw=true bypasses smoothing.",
    { name: z.string(), raw: z.boolean().optional() });

  simpleTool(server, client, "flax_input_action", "input.get_action",
    "Read an input action state (e.g. Jump, Fire).",
    { name: z.string() });

  simpleTool(server, client, "flax_input_key", "input.get_key",
    "Read keyboard key state. mode: down (held), pressed (this frame), up (released this frame). Key names from FlaxEngine.KeyboardKeys (e.g. Spacebar, A, LeftShift; 'Space' is accepted as an alias).",
    { key: z.string(), mode: z.enum(["down", "pressed", "up"]).optional() });

  simpleTool(server, client, "flax_input_mouse_button", "input.get_mouse_button",
    "Read mouse button state (Left, Right, Middle).",
    { button: z.string().optional(), mode: z.enum(["down", "pressed", "up"]).optional() });

  simpleTool(server, client, "flax_input_mouse_position", "input.mouse_position",
    "Get mouse position, screen position, delta and scroll delta.",
    {});

  // Audio
  simpleTool(server, client, "flax_audio_play", "audio.play",
    "Play an AudioSource (actor itself or child). Optionally set the AudioClip asset, volume, loop and pitch first.",
    {
      actorId,
      clip: z.string().optional().describe("AudioClip asset path or GUID"),
      volume: z.number().optional(),
      loop: z.boolean().optional(),
      pitch: z.number().optional(),
    });

  simpleTool(server, client, "flax_audio_stop", "audio.stop", "Stop an AudioSource.", { actorId });
  simpleTool(server, client, "flax_audio_pause", "audio.pause", "Pause an AudioSource.", { actorId });

  // Animation
  simpleTool(server, client, "flax_animation_play_slot", "animation.play_slot",
    "Play an Animation asset on an AnimatedModel slot (default slot name 'Slot').",
    {
      actorId,
      animation: z.string().describe("Animation asset path or GUID"),
      slot: z.string().optional(),
      speed: z.number().optional(),
      blendIn: z.number().optional(),
      blendOut: z.number().optional(),
      loops: z.number().int().optional().describe("Loop count (default 1)"),
    });

  simpleTool(server, client, "flax_animation_stop_slot", "animation.stop_slot",
    "Stop slot animation on an AnimatedModel (all slots or a specific one).",
    { actorId, slot: z.string().optional(), animation: z.string().optional() });

  simpleTool(server, client, "flax_animation_set_parameter", "animation.set_parameter",
    "Set an animation graph parameter on an AnimatedModel (bool, float, trigger...).",
    { actorId, name: z.string(), value: z.any() });

  // Particles
  simpleTool(server, client, "flax_particles_play", "particles.play", "Play a ParticleEffect.", { actorId });
  simpleTool(server, client, "flax_particles_stop", "particles.stop", "Stop a ParticleEffect.", { actorId });
  simpleTool(server, client, "flax_particles_pause", "particles.pause", "Pause a ParticleEffect.", { actorId });
  simpleTool(server, client, "flax_particles_reset", "particles.reset", "Reset a ParticleEffect simulation.", { actorId });
  simpleTool(server, client, "flax_particles_set_parameter", "particles.set_parameter",
    "Set a particle emitter parameter (track name + parameter name, see flax_particles_parameters). Fails if the parameter does not exist.",
    { actorId, track: z.string(), name: z.string(), value: z.any() });

  // Settings
  simpleTool(server, client, "flax_settings_get", "settings.get",
    "Read game settings. Without name: the whole GameSettings object. With name: one category JSON (Physics, Graphics, Input, Time, Audio, Navigation, Network, Streaming, LayersAndTags, Localization, WindowsPlatform...).",
    { name: z.string().optional() });

  simpleTool(server, client, "flax_settings_apply", "settings.apply",
    "Re-apply game settings to the engine (after editing settings assets).",
    {});

  // Visual Script
  simpleTool(server, client, "flax_create_visual_script", "viscript.create",
    "Create a Visual Script asset graph (e.g. Content/Scripts/MyVisualScript.flax).",
    {
      path: z.string(),
      baseTypename: z.string().optional().describe("Base script type (default FlaxEngine.Script)"),
    });

  // Environment
  simpleTool(server, client, "flax_bake_env_probe", "env.bake_probe",
    "Bake an EnvironmentProbe cubemap.",
    { actorId, timeout: z.number().optional() });
}