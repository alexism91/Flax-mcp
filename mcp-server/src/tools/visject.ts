import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

const assetRef = z.string().describe("Visject-based asset path or GUID (Material, MaterialFunction, ParticleEmitter, ParticleEmitterFunction, AnimationGraph, AnimationGraphFunction, VisualScript)");

export function registerVisjectTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_visject_inspect", "visject.inspect",
    "Inspect a Visject node graph: nodes (id, title, archetype group/type ids, position, values) and boxes (id, input/output, type, connections). Opens the asset editor window. Use this to discover node ids and archetype ids before editing.",
    { asset: assetRef });

  simpleTool(server, client, "flax_visject_parameter_archetype", "visject.parameter_archetype",
    "Get the group/type archetype ids of the 'Get Parameter' node for a material-like surface, to spawn parameter nodes with flax_visject_add_node (values: [parameterName, ...]).",
    { asset: assetRef });

  simpleTool(server, client, "flax_visject_add_parameter", "visject.add_parameter",
    "Create a new surface parameter (like the editor's New Parameter) and spawn its getter node. Types: Float, Bool, Int, Vector2/3/4, Color, Texture, CubeTexture. Save afterwards with flax_visject_save to expose it on the material.",
    {
      asset: assetRef,
      name: z.string(),
      type: z.string().optional(),
      isPublic: z.boolean().optional(),
      value: z.any().optional(),
      x: z.number().optional(),
      y: z.number().optional(),
    });

  simpleTool(server, client, "flax_visject_set_node_value", "visject.set_node_value",
    "Set a node value by index (e.g. a constant, a parameter name, a texture reference). Value type is inferred from the current value.",
    {
      asset: assetRef,
      node: z.number().int().describe("Node id from visject.inspect"),
      index: z.number().int().describe("Value index within the node"),
      value: z.any(),
    });

  simpleTool(server, client, "flax_visject_add_node", "visject.add_node",
    "Spawn a node in the graph by archetype group/type ids (discover them via visject.inspect on existing nodes, e.g. material parameter nodes). Optional initial values.",
    {
      asset: assetRef,
      group: z.number().int(),
      type: z.number().int(),
      x: z.number().optional(),
      y: z.number().optional(),
      values: z.array(z.any()).optional(),
    });

  simpleTool(server, client, "flax_visject_connect", "visject.connect",
    "Connect an output box of one node to an input box of another.",
    {
      asset: assetRef,
      fromNode: z.number().int(),
      fromBox: z.number().int(),
      toNode: z.number().int(),
      toBox: z.number().int(),
    });

  simpleTool(server, client, "flax_visject_delete_node", "visject.delete_node",
    "Delete a node (and its connections) from the graph.",
    { asset: assetRef, node: z.number().int() });

  simpleTool(server, client, "flax_visject_save", "visject.save",
    "Save the modified graph back to the asset (uses the editor window save when available).",
    { asset: assetRef });
}