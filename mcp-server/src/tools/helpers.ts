import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";

export const vec3 = z.object({ x: z.number(), y: z.number(), z: z.number() }).describe("Vector with x/y/z components (Flax units: 1 unit = 1 cm)");
export const quat = z.object({ x: z.number(), y: z.number(), z: z.number(), w: z.number() }).describe("Quaternion rotation");
export const euler = z.object({ x: z.number(), y: z.number(), z: z.number() }).describe("Euler angles in degrees (pitch, yaw, roll)");

export function textResult(value: unknown) {
  return {
    content: [{ type: "text" as const, text: typeof value === "string" ? value : JSON.stringify(value, null, 2) }],
  };
}

export function errorResult(err: unknown) {
  return {
    content: [{ type: "text" as const, text: `Error: ${err instanceof Error ? err.message : String(err)}` }],
    isError: true,
  };
}

/** Registers a tool that maps 1:1 to a bridge command. */
export function simpleTool(
  server: McpServer,
  client: FlaxClient,
  name: string,
  command: string,
  description: string,
  shape: Record<string, z.ZodTypeAny>,
  timeoutMs = 30000,
): void {
  server.registerTool(name, { description, inputSchema: shape }, async (args: Record<string, unknown>) => {
    try {
      const result = await client.command(command, args ?? {}, timeoutMs);
      return textResult(result);
    } catch (err) {
      return errorResult(err);
    }
  });
}