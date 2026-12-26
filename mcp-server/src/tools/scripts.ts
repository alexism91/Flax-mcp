import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { errorResult, simpleTool, textResult } from "./helpers.js";

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

export function registerScriptTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_list_scripts", "script.list",
    "List all loaded game script types and the C# script files in the project Source folder.",
    { includeFiles: z.boolean().optional() });

  simpleTool(server, client, "flax_create_script", "script.create",
    "Create a new C# gameplay script in the project Source folder and trigger compilation. Templates: empty, rotator, mover. The class derives from FlaxEngine.Script.",
    {
      name: z.string().describe("Script class name (valid C# identifier)"),
      folder: z.string().optional().describe("Subfolder under Source (default: first game module folder, e.g. Game)"),
      template: z.enum(["empty", "rotator", "mover"]).optional(),
      overwrite: z.boolean().optional(),
      compile: z.boolean().optional().describe("Trigger compilation (default true)"),
    });

  simpleTool(server, client, "flax_read_script", "script.read",
    "Read the source code of a script (by class name or file path).",
    {
      name: z.string().optional(),
      path: z.string().optional(),
    });

  simpleTool(server, client, "flax_update_script", "script.update",
    "Replace the full source code of a script and trigger recompilation.",
    {
      name: z.string().optional(),
      path: z.string().optional(),
      content: z.string().describe("Complete new C# source code"),
      compile: z.boolean().optional(),
    });

  simpleTool(server, client, "flax_delete_script", "script.delete",
    "Delete a script file from the project.",
    {
      name: z.string().optional(),
      path: z.string().optional(),
    });

  server.registerTool(
    "flax_compile_scripts",
    {
      description: "Compile the project C# scripts (hot-reload) and wait for the result. Returns compilation status; check lastResultSuccess. Transient connection errors during hot-reload are tolerated.",
      inputSchema: {
        waitSeconds: z.number().optional().describe("Max seconds to wait for compilation (default 120)"),
      },
    },
    async (args: { waitSeconds?: number }) => {
      try {
        const start = (await client.command("script.compile", {})) as { started?: boolean; alreadyCompiling?: boolean };
        const deadline = Date.now() + (args.waitSeconds ?? 120) * 1000;
        let status: Record<string, unknown> = {};
        await sleep(500);
        while (Date.now() < deadline) {
          try {
            status = (await client.command("script.compile_status", {}, 10000)) as Record<string, unknown>;
            if (!status.isCompiling) break;
          } catch {
            // Editor may be reloading scripts; keep polling.
          }
          await sleep(700);
        }
        return textResult({ ...start, ...status });
      } catch (err) {
        return errorResult(err);
      }
    },
  );

  simpleTool(server, client, "flax_compile_status", "script.compile_status",
    "Get the current script compilation state without triggering a build.",
    {});
}