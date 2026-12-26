import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

const target = z
  .union([z.string(), z.object({ actor: z.string(), component: z.string().optional() })])
  .optional()
  .describe("Instance target: object GUID, actor name/path, or {actor, component}. Omit for static members.");

export function registerApiTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_list_types", "api.list_types",
    "Discover any loaded engine/game/plugin C# type. Filter by name substring, assembly or base type (e.g. baseType=FlaxEngine.Actor). Use with flax_type_info and flax_call_method to reach the entire engine API.",
    {
      nameContains: z.string().optional(),
      assembly: z.string().optional(),
      baseType: z.string().optional(),
      limit: z.number().int().optional(),
    });

  simpleTool(server, client, "flax_type_info", "api.type_info",
    "Inspect a type: methods with signatures, properties, fields, events, enum values. Works for any engine type (FlaxEngine.*, FlaxEditor.*) and game types.",
    {
      type: z.string().describe("Type short or full name (e.g. FlaxEngine.Physics)"),
      includeInherited: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_call_method", "api.call",
    "Call any public method of the engine API by reflection. Static: provide 'type'. Instance: provide 'target' (GUID, actor name/path, or {actor, component}). Arguments are converted from JSON to parameter types. ref/out parameters are not supported (use flax_execute_csharp for those).",
    {
      type: z.string().optional().describe("Type name for static calls"),
      target,
      method: z.string(),
      args: z.array(z.any()).optional().describe("Positional arguments as JSON values"),
    });

  simpleTool(server, client, "flax_get_property", "api.get_property",
    "Read any public property, static (e.g. FlaxEngine.Time.TimeScale, FlaxEngine.Screen.Size, FlaxEngine.Physics.Gravity) or instance (provide target).",
    {
      type: z.string().optional(),
      target,
      property: z.string(),
    });

  simpleTool(server, client, "flax_set_property", "api.set_property",
    "Write any public writable property, static or instance. Not recorded in undo history (use the dedicated actor tools for undoable edits).",
    {
      type: z.string().optional(),
      target,
      property: z.string(),
      value: z.any(),
    });

  simpleTool(server, client, "flax_create_object", "api.create_object",
    "Create any FlaxEngine.Object-derived instance by type name (not spawned into a scene). Returns its id; spawn actors with flax_spawn_actor instead.",
    { type: z.string() });

  simpleTool(server, client, "flax_create_virtual_asset", "api.create_virtual_asset",
    "Create an in-memory virtual asset of any asset type (e.g. FlaxEngine.MaterialInstance, FlaxEngine.JsonAsset).",
    { type: z.string() });
}