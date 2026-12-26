import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

export function registerAssetTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_list_assets", "asset.list",
    "Browse the project content database. Filter by folder (e.g. Content/Materials), item type (Asset, Scene, Script, Folder) and asset type name substring (e.g. Material, Model, Texture).",
    {
      folder: z.string().optional().describe("Content folder path (default: project Content root)"),
      recursive: z.boolean().optional().describe("Include subfolders (default true)"),
      itemType: z.string().optional().describe("Asset | Scene | Script | Folder"),
      type: z.string().optional().describe("Asset type name substring filter"),
      limit: z.number().int().optional().describe("Max items (default 500)"),
    });

  simpleTool(server, client, "flax_asset_info", "asset.info",
    "Get asset metadata: id, path, type, loaded state, source import path and referenced assets.",
    {
      id: z.string().optional().describe("Asset GUID"),
      path: z.string().optional().describe("Asset path"),
    });

  simpleTool(server, client, "flax_import_asset", "asset.import",
    "Import an external file (model, texture, audio, scene...) into the project content using default import settings. Waits for the import to finish and returns the created assets.",
    {
      sourcePath: z.string().describe("Absolute path of the file to import"),
      targetFolder: z.string().optional().describe("Destination content folder (default: Content root)"),
    },
    150000);

  simpleTool(server, client, "flax_create_asset", "asset.create",
    "Create a new asset: Material, MaterialInstance, ParticleEmitter, ParticleSystem, Animation, AnimationGraph, AnimationGraphFunction, BehaviorTree, CollisionData, SceneAnimation, SkeletonMask, MaterialFunction, ParticleEmitterFunction.",
    {
      type: z.string().describe("Asset type name"),
      path: z.string().describe("Output asset path (e.g. Content/Materials/M_MyMaterial.flax)"),
    });

  simpleTool(server, client, "flax_delete_asset", "asset.delete",
    "Delete an asset from the project (by GUID or path).",
    {
      id: z.string().optional(),
      path: z.string().optional(),
    });

  simpleTool(server, client, "flax_move_asset", "asset.move",
    "Move/rename an asset to a new path.",
    {
      id: z.string().optional(),
      path: z.string().optional(),
      newPath: z.string(),
    });

  simpleTool(server, client, "flax_assign_material", "material.assign",
    "Assign a material to a StaticModel/AnimatedModel actor material slot (undoable).",
    {
      actorId: z.string().describe("Model actor GUID/name/path"),
      material: z.string().describe("Material asset path or GUID"),
      entryIndex: z.number().int().optional().describe("Material slot index (default 0)"),
    });

  simpleTool(server, client, "flax_set_material_parameter", "material.set_parameter",
    "Set a material parameter value (prefer MaterialInstance assets). Value type is inferred from the current parameter value.",
    {
      material: z.string().describe("Material asset path or GUID"),
      name: z.string().describe("Parameter name"),
      value: z.any().describe("Number, {x,y,z}, {r,g,b,a}, string, boolean..."),
    });
}