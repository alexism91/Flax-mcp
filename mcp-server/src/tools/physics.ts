import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool, vec3 } from "./helpers.js";

export function registerPhysicsTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_raycast", "physics.raycast",
    "Cast a physics ray and return the hit point, normal, distance and collider actor.",
    {
      origin: vec3,
      direction: vec3,
      maxDistance: z.number().optional().describe("Default 10000"),
      layerMask: z.number().int().optional().describe("Bitmask (default all layers)"),
      hitTriggers: z.boolean().optional().describe("Default true"),
    });

  simpleTool(server, client, "flax_overlap_sphere", "physics.overlap_sphere",
    "Find all colliders overlapping a sphere.",
    {
      center: vec3,
      radius: z.number().optional().describe("Default 100"),
      layerMask: z.number().int().optional(),
      hitTriggers: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_set_gravity", "physics.set_gravity",
    "Set the global physics gravity vector (default Flax gravity is (0, -981, 0)).",
    { gravity: vec3 });

  simpleTool(server, client, "flax_add_force", "physics.add_force",
    "Apply a force to an actor's RigidBody (actor itself or child). Modes: Force, Acceleration, Impulse, VelocityChange.",
    {
      actorId: z.string(),
      force: vec3,
      mode: z.enum(["Force", "Acceleration", "Impulse", "VelocityChange"]).optional(),
    });

  simpleTool(server, client, "flax_add_torque", "physics.add_torque",
    "Apply a torque to an actor's RigidBody.",
    {
      actorId: z.string(),
      torque: vec3,
      mode: z.enum(["Force", "Acceleration", "Impulse", "VelocityChange"]).optional(),
    });
}