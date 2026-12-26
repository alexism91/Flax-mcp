import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

export function registerCodeTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_execute_csharp", "code.execute",
    "Execute arbitrary C# statements inside the Flax Editor with full access to every engine/editor/game API (compiled with Roslyn, run on the main thread). Default usings: System, System.Collections.Generic, System.Linq, System.Reflection, FlaxEngine, FlaxEditor, Newtonsoft.Json.Linq. The code may 'return' a value (serialized to JSON). Example: 'var cam = Level.FindActor<Camera>(); return cam.FieldOfView;'. Powerful but unsafe: only run trusted code.",
    {
      code: z.string().describe("C# statements (method body). May return a value."),
      usings: z.array(z.string()).optional().describe("Extra using directives (e.g. Game, FlaxEditor.GUI)"),
    },
    180000);
}