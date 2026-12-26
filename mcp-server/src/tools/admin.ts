import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

export function registerAdminTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_config_targets", "mcp.config_targets",
    "List the supported MCP client applications (VS Code, Cursor, Claude Code, Claude Desktop, Qwen Code/CLI, Windsurf, Gemini CLI) with their config file path and JSON root key.",
    {});

  simpleTool(server, client, "flax_install_config", "mcp.export_config",
    "Install/merge the flax MCP server entry into a client application config (app: vscode, cursor, claude-code, claude-desktop, qwen, qwen-project, windsurf, gemini). Optional path overrides the default location; app=generic with a path writes a standalone mcpServers file.",
    {
      app: z.string().describe("Target application machine name, or 'generic'"),
      path: z.string().optional().describe("Override destination file path"),
    });

  simpleTool(server, client, "flax_server_start", "mcp.server_start",
    "Start the flax-mcp Node server as a child process of the editor (stdio kept open). Clients normally spawn their own instance via mcp.json; this is for verification/keep-alive.",
    {});

  simpleTool(server, client, "flax_server_stop", "mcp.server_stop",
    "Stop the editor-launched MCP server process.",
    {});

  simpleTool(server, client, "flax_server_status", "mcp.server_status",
    "Get MCP server process state (running, PID), resolved server entry path and bridge port.",
    {});
}