import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { errorResult, simpleTool, textResult } from "./helpers.js";

export function registerProjectTools(server: McpServer, client: FlaxClient): void {
  server.registerTool(
    "flax_ping",
    {
      description: "Check that the Flax Editor bridge is reachable. Returns plugin version, project path, engine version and play mode state. Use this first to diagnose connection issues.",
      inputSchema: {},
    },
    async () => {
      try {
        return textResult(await client.ping());
      } catch (err) {
        return errorResult(err);
      }
    },
  );

  simpleTool(server, client, "flax_project_info", "project.info",
    "Get information about the currently open Flax project: name, paths (project/content/source/cache), engine version, default scene, targets and references.",
    {});

  simpleTool(server, client, "flax_save_all", "project.save_all",
    "Save all modified scenes and content assets in the editor (equivalent to File > Save All).",
    {});
}