import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool, vec3, euler } from "./helpers.js";

const actorId = z.string().describe("Actor GUID, name or hierarchy path");

export function registerWorldTools(server: McpServer, client: FlaxClient): void {
  // Particles
  simpleTool(server, client, "flax_particles_parameters", "particles.get_parameters",
    "List exposed parameters of a ParticleEffect (track name, parameter name, type, value).",
    { actorId });

  simpleTool(server, client, "flax_particles_info", "particles.get_info",
    "Get ParticleEffect state: playing, looping, particle count, simulation speed, particle system asset.",
    { actorId });

  simpleTool(server, client, "flax_particles_spawn", "particles.spawn",
    "Spawn a burst of particles on an emitter track.",
    { actorId, count: z.number().int().optional(), track: z.string().optional() });

  // Terrain
  simpleTool(server, client, "flax_terrain_info", "terrain.get_info",
    "Get terrain layout: patch size, chunk size, heightmap size, LODs, patch count, material.",
    { actorId });

  simpleTool(server, client, "flax_terrain_setup", "terrain.setup",
    "Configure a terrain: LOD count, chunk size and number of patches (creates patches).",
    {
      actorId,
      lodCount: z.number().int().optional(),
      chunkSize: z.number().int().optional(),
      patchesX: z.number().int().optional(),
      patchesZ: z.number().int().optional(),
    });

  simpleTool(server, client, "flax_terrain_heightmap", "terrain.set_heightmap",
    "Upload a heightmap for one terrain patch (float array, size must match the patch heightmap resolution; optional holes mask).",
    {
      actorId,
      patchX: z.number().int(),
      patchZ: z.number().int(),
      heights: z.array(z.number()),
      holes: z.array(z.number().int()).optional(),
      forceVirtualStorage: z.boolean().optional(),
    });

  // Foliage
  simpleTool(server, client, "flax_foliage_info", "foliage.get_info",
    "Get foliage types and instance counts of a Foliage actor.",
    { actorId });

  simpleTool(server, client, "flax_foliage_add_type", "foliage.add_type",
    "Add a foliage type from a Model asset.",
    { actorId, model: z.string().describe("Model asset path or GUID") });

  simpleTool(server, client, "flax_foliage_clear", "foliage.clear",
    "Remove all painted foliage instances.",
    { actorId });

  // UI
  simpleTool(server, client, "flax_ui_tree", "ui.get_tree",
    "Get the UI control tree of a UICanvas (types, visibility, bounds, children paths).",
    { actorId, depth: z.number().int().optional() });

  // Navigation
  simpleTool(server, client, "flax_nav_info", "nav.get_info",
    "Get NavMesh properties (cell size, agent radius/height, tiles...).",
    { actorId });

  // Scene
  simpleTool(server, client, "flax_scene_info", "scene.get_info",
    "Get scene metadata: id, name, path, lightmap settings and world bounds.",
    { id: z.string().optional().describe("Scene GUID/name/path (default: first loaded scene)") });

  // Physics casts
  simpleTool(server, client, "flax_sphere_cast", "physics.sphere_cast",
    "Cast a sphere along a direction and return the hit.",
    {
      center: vec3,
      radius: z.number().optional(),
      direction: vec3,
      maxDistance: z.number().optional(),
      layerMask: z.number().int().optional(),
      hitTriggers: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_box_cast", "physics.box_cast",
    "Cast an oriented box along a direction and return the hit.",
    {
      center: vec3,
      halfExtents: vec3,
      direction: vec3,
      rotation: euler.optional(),
      maxDistance: z.number().optional(),
      layerMask: z.number().int().optional(),
      hitTriggers: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_line_cast", "physics.line_cast",
    "Cast a line segment between two points and return the hit.",
    {
      start: vec3,
      end: vec3,
      layerMask: z.number().int().optional(),
      hitTriggers: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_overlap_box", "physics.overlap_box",
    "Find all colliders overlapping an oriented box.",
    {
      center: vec3,
      halfExtents: vec3,
      rotation: euler.optional(),
      layerMask: z.number().int().optional(),
      hitTriggers: z.boolean().optional(),
    });
}