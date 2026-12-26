import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

const unsavedArg = z.enum(["error", "save", "discard"]).optional()
  .describe("What to do with unsaved changes of the scenes being closed: error = refuse (default), save, or discard");

export function registerSceneTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_list_scenes", "scene.list",
    "List all scenes currently loaded in the editor with their id, name, asset path, edited state and actor count.",
    {});

  simpleTool(server, client, "flax_open_scene", "scene.open",
    "Open a scene asset in the editor. Provide the scene asset GUID (id) or its path (e.g. Content/Scenes/Level.scene). Refused if an open scene has unsaved changes, unless 'unsaved' or 'additive' is set. Loading is asynchronous: poll flax_list_scenes to confirm.",
    {
      id: z.string().optional().describe("Scene asset GUID"),
      path: z.string().optional().describe("Scene asset path (absolute or project-relative)"),
      additive: z.boolean().optional().describe("Load additively on top of current scenes (default false)"),
      unsaved: unsavedArg,
    });

  simpleTool(server, client, "flax_close_scene", "scene.close",
    "Close a loaded scene (by GUID, name or asset path). Refused if it has unsaved changes, unless 'unsaved' is set.",
    {
      id: z.string().describe("Scene GUID, name or asset path"),
      unsaved: unsavedArg,
    });

  simpleTool(server, client, "flax_save_scene", "scene.save",
    "Save one loaded scene (id/name/path) or all scenes (all=true or no id).",
    {
      id: z.string().optional().describe("Scene GUID, name or asset path"),
      all: z.boolean().optional().describe("Save all scenes"),
    });

  simpleTool(server, client, "flax_create_scene", "scene.create",
    "Create a new empty scene asset and open it. Refused if an open scene has unsaved changes, unless 'unsaved' or open=false is set. Flax scenes use the .scene extension (a .flax suffix is converted automatically). Path example: Content/Scenes/MyLevel.scene",
    {
      path: z.string().describe("Asset path for the new scene (.scene)"),
      open: z.boolean().optional().describe("Open the scene after creation (default true)"),
      unsaved: unsavedArg,
    });

  simpleTool(server, client, "flax_scene_hierarchy", "scene.hierarchy",
    "Get the actor hierarchy tree of loaded scenes (or a specific scene/actor subtree). Returns ids, names, types, scripts and children. Use the returned GUIDs with other actor tools.",
    {
      sceneId: z.string().optional().describe("Restrict to one scene (GUID, name or path)"),
      rootId: z.string().optional().describe("Start from a specific actor (GUID/name/path)"),
      depth: z.number().int().optional().describe("Max depth (default 8)"),
      includeScripts: z.boolean().optional().describe("Include attached scripts (default true)"),
      limit: z.number().int().optional().describe("Max nodes (default 2000)"),
    });

  simpleTool(server, client, "flax_reload_scenes", "scene.reload",
    "Reload all open scenes from disk (discards unsaved changes).",
    {});
}