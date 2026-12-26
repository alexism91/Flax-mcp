import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { simpleTool } from "./helpers.js";

export function registerBuildTools(server: McpServer, client: FlaxClient): void {
  simpleTool(server, client, "flax_build_game", "build.game",
    "Cook and build the game for a target platform (runs asynchronously; poll flax_build_status). Platforms: Windows64, Windows32, WindowsARM64, LinuxX64, MacOSx64, MacOSARM64, AndroidARM64, iOSARM64, Web. Configurations: Debug, Development, Release.",
    {
      platform: z.string().optional().describe("Default Windows64"),
      configuration: z.enum(["Debug", "Development", "Release"]).optional(),
      outputPath: z.string().optional().describe("Default <project>/Output/<platform>"),
      preset: z.string().optional().describe("Build preset name (from Game Settings)"),
      presetTarget: z.string().optional(),
    });

  simpleTool(server, client, "flax_build_status", "build.status",
    "Check whether a game build is running.",
    {});

  simpleTool(server, client, "flax_cancel_build", "build.cancel",
    "Cancel the running game build.",
    { waitForEnd: z.boolean().optional() });
}