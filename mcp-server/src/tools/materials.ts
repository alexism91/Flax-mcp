import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

const materialRef = z.string().describe("Material asset path or GUID");

export function registerMaterialTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_material_parameters", "material.list_parameters",
    "List all parameters of a material/instance with name, type (Float, Vector3, Color, Texture...), public/override flags and current value.",
    { material: materialRef });

  simpleTool(server, client, "flax_material_get_parameter", "material.get_parameter",
    "Read one material parameter value by name.",
    { material: materialRef, name: z.string() });

  simpleTool(server, client, "flax_material_info", "material.get_info",
    "Read MaterialInfo: Domain, BlendMode, ShadingModel, UsageFlags, FeaturesFlags, CullMode, thresholds, tessellation...",
    { material: materialRef });

  simpleTool(server, client, "flax_material_create_instance", "material.create_instance",
    "Create a MaterialInstance asset from a base material (overrides can then be set with flax_set_material_parameter).",
    {
      baseMaterial: materialRef,
      path: z.string().describe("Output asset path (e.g. Content/Materials/MI_MyMat.flax)"),
    });
}