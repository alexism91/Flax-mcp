import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { FlaxClient } from "../client.js";
import { registerProjectTools } from "./project.js";
import { registerSceneTools } from "./scenes.js";
import { registerActorTools } from "./actors.js";
import { registerComponentTools } from "./components.js";
import { registerAssetTools } from "./assets.js";
import { registerScriptTools } from "./scripts.js";
import { registerEditorTools } from "./editor.js";
import { registerPhysicsTools } from "./physics.js";
import { registerBuildTools } from "./build.js";
import { registerApiTools } from "./api.js";
import { registerCodeTools } from "./code.js";
import { registerSubsystemTools } from "./subsystems.js";
import { registerMaterialTools } from "./materials.js";
import { registerVisjectTools } from "./visject.js";
import { registerRigTools } from "./rig.js";
import { registerWorldTools } from "./world.js";
import { registerAdminTools } from "./admin.js";

export function registerAllTools(server: McpServer, client: FlaxClient): void {
  registerProjectTools(server, client);
  registerSceneTools(server, client);
  registerActorTools(server, client);
  registerComponentTools(server, client);
  registerAssetTools(server, client);
  registerScriptTools(server, client);
  registerEditorTools(server, client);
  registerPhysicsTools(server, client);
  registerBuildTools(server, client);
  registerApiTools(server, client);
  registerCodeTools(server, client);
  registerSubsystemTools(server, client);
  registerMaterialTools(server, client);
  registerVisjectTools(server, client);
  registerRigTools(server, client);
  registerWorldTools(server, client);
  registerAdminTools(server, client);
}