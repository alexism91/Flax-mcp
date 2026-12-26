#!/usr/bin/env node
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { FlaxClient } from "./client.js";
import { registerAllTools } from "./tools/index.js";

const server = new McpServer({
  name: "flax-mcp",
  version: "1.0.0",
});

const client = new FlaxClient();
registerAllTools(server, client);

const transport = new StdioServerTransport();
await server.connect(transport);
console.error("[flax-mcp] Flax Engine MCP server started (stdio). Bridge: http://127.0.0.1:" + (process.env.FLAX_MCP_PORT ?? "8765"));