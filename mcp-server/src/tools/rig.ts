import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

const actorId = z.string().describe("Actor GUID, name or hierarchy path (with an AnimatedModel)");
const bone = z.union([z.string(), z.number().int()]).describe("Bone name or skeleton node index");
const matrix = z.array(z.number()).length(16).describe("4x4 matrix, row-major (16 numbers)");

export function registerRigTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_rig_bones", "rig.get_bones",
    "Get the skeleton of an AnimatedModel: nodes (names/parents), bones and blend shape names.",
    { actorId });

  simpleTool(server, client, "flax_rig_bone_transform", "rig.get_bone_transform",
    "Read a bone/node transformation matrix (local by default, world=true for world space).",
    { actorId, bone, world: z.boolean().optional() });

  simpleTool(server, client, "flax_rig_set_bone_transform", "rig.set_bone_transform",
    "Override a bone/node transformation matrix (pose manipulation).",
    { actorId, bone, transform: matrix, world: z.boolean().optional() });

  simpleTool(server, client, "flax_rig_master_pose", "rig.set_master_pose",
    "Make an AnimatedModel follow the pose of another AnimatedModel (master pose component).",
    { actorId, masterActorId: z.string() });

  simpleTool(server, client, "flax_blend_shapes", "animation.get_blend_shapes",
    "List blend shapes (morph targets) of an AnimatedModel with current weights.",
    { actorId });

  simpleTool(server, client, "flax_set_blend_shape", "animation.set_blend_shape",
    "Set a blend shape weight (0..1).",
    { actorId, name: z.string(), weight: z.number() });

  simpleTool(server, client, "flax_anim_parameters", "animation.get_parameters",
    "List animation graph parameters (name, type, value, public) and the assigned AnimationGraph asset.",
    { actorId });

  simpleTool(server, client, "flax_anim_info", "animation.get_info",
    "Get an Animation asset's duration, length and frame rate.",
    { animation: z.string().describe("Animation asset path or GUID") });

  simpleTool(server, client, "flax_anim_reset", "animation.reset",
    "Reset the animation state of an AnimatedModel.",
    { actorId });

  simpleTool(server, client, "flax_scene_animation_play", "scene_animation.play",
    "Play a SceneAnimationPlayer (optionally set speed/loop first).",
    { actorId, speed: z.number().optional(), loop: z.boolean().optional() });

  simpleTool(server, client, "flax_scene_animation_pause", "scene_animation.pause",
    "Pause a SceneAnimationPlayer.",
    { actorId });

  simpleTool(server, client, "flax_scene_animation_stop", "scene_animation.stop",
    "Stop a SceneAnimationPlayer.",
    { actorId });
}