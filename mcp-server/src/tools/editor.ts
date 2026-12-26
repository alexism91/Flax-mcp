import fs from "node:fs";
import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { errorResult, simpleTool, textResult } from "./helpers.js";

export function registerEditorTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_editor_state", "editor.state",
    "Get editor state: play mode, pause, time scale, FPS, compilation, undo/redo availability, selection and scene dirty flags.",
    {});

  simpleTool(server, client, "flax_play", "editor.play",
    "Start play mode. mode=scenes plays the edited scenes in the editor viewport; mode=game plays in the Game window. Poll flax_editor_state to confirm.",
    { mode: z.enum(["scenes", "game"]).optional() });

  simpleTool(server, client, "flax_stop", "editor.stop",
    "Stop play mode.",
    {});

  simpleTool(server, client, "flax_pause", "editor.pause",
    "Pause/resume play mode. Omit 'paused' to toggle.",
    { paused: z.boolean().optional() });

  simpleTool(server, client, "flax_step_frame", "editor.step",
    "Advance one frame while paused in play mode.",
    {});

  simpleTool(server, client, "flax_undo", "editor.undo",
    "Perform one editor undo step.",
    {});

  simpleTool(server, client, "flax_redo", "editor.redo",
    "Perform one editor redo step.",
    {});

  server.registerTool(
    "flax_screenshot",
    {
      description: "Capture a screenshot and return it as an image. mode=viewport (editor scene view, default), game (Game window), screen (game screen). The PNG is saved under the project Cache/mcp folder unless a path is given.",
      inputSchema: {
        mode: z.enum(["viewport", "game", "screen"]).optional(),
        path: z.string().optional().describe("Output PNG path (absolute or project-relative)"),
      },
    },
    async (args: { mode?: string; path?: string }) => {
      try {
        const result = (await client.command("editor.screenshot", args ?? {}, 45000)) as { path: string; sizeBytes: number; mode: string };
        const content: Array<{ type: "text"; text: string } | { type: "image"; data: string; mimeType: string }> = [
          { type: "text", text: JSON.stringify(result, null, 2) },
        ];
        if (result.sizeBytes > 0 && result.sizeBytes < 8 * 1024 * 1024) {
          try {
            const data = fs.readFileSync(result.path).toString("base64");
            content.push({ type: "image", data, mimeType: "image/png" });
          } catch {
            // File unreadable from this process; the path is still returned.
          }
        }
        return { content };
      } catch (err) {
        return errorResult(err);
      }
    },
  );

  simpleTool(server, client, "flax_get_logs", "editor.logs",
    "Get recent engine log messages captured by the plugin (newest last). Filter by level: Info, Warning, Error, Fatal.",
    {
      count: z.number().int().optional().describe("Max entries (default 100)"),
      level: z.string().optional().describe("Only this log level"),
    });

  simpleTool(server, client, "flax_set_time_scale", "editor.set_time_scale",
    "Set the game time scale (0 = frozen, 1 = normal).",
    { scale: z.number() });

  simpleTool(server, client, "flax_refresh_assets", "editor.refresh_assets",
    "Refresh the content database (rescan the Content folder).",
    {});

  simpleTool(server, client, "flax_bake_lightmaps", "editor.bake_lightmaps",
    "Start (or cancel) lightmap baking for the open scenes. Runs asynchronously in the editor.",
    {});

  simpleTool(server, client, "flax_build_navmesh", "editor.build_navmesh",
    "Build the navigation mesh for the open scenes.",
    {});

  simpleTool(server, client, "flax_build_csg", "editor.build_csg",
    "Rebuild CSG (geometry brushes) for the open scenes.",
    {});
}