#!/usr/bin/env node
/**
 * End-to-end test against a RUNNING Flax Editor with the FlaxMCP plugin loaded.
 * Exercises the full MCP stack (stdio JSON-RPC -> HTTP bridge -> editor main thread).
 *
 * Usage: node scripts/e2e.mjs
 * Env: FLAX_MCP_PORT / FLAX_PROJECT / FLAX_MCP_TOKEN (same as the server)
 */
import { spawn } from "node:child_process";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const entry = path.resolve(__dirname, "..", "dist", "index.js");

const child = spawn(process.execPath, [entry], { stdio: ["pipe", "pipe", "pipe"] });
let buffer = "";
const pending = new Map();
let nextId = 1;
let stderr = "";
child.stderr.on("data", (c) => (stderr += c.toString()));
child.stdout.on("data", (chunk) => {
  buffer += chunk.toString();
  let idx;
  while ((idx = buffer.indexOf("\n")) >= 0) {
    const line = buffer.slice(0, idx).trim();
    buffer = buffer.slice(idx + 1);
    if (!line) continue;
    try {
      const msg = JSON.parse(line);
      if (msg.id != null && pending.has(msg.id)) {
        const { resolve, reject, timer } = pending.get(msg.id);
        clearTimeout(timer);
        pending.delete(msg.id);
        if (msg.error) reject(new Error(JSON.stringify(msg.error)));
        else resolve(msg.result);
      }
    } catch {}
  }
});

function request(method, params, timeoutMs = 60000) {
  const id = nextId++;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      pending.delete(id);
      reject(new Error(`Timeout waiting for ${method}`));
    }, timeoutMs);
    pending.set(id, { resolve, reject, timer });
    child.stdin.write(JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n");
  });
}
const notify = (method, params) => child.stdin.write(JSON.stringify({ jsonrpc: "2.0", method, params }) + "\n");
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function callTool(name, args = {}, timeoutMs = 60000) {
  const res = await request("tools/call", { name, arguments: args }, timeoutMs);
  const text = res.content?.find((c) => c.type === "text")?.text ?? "";
  if (res.isError) throw new Error(`${name}: ${text}`);
  let json = null;
  try { json = JSON.parse(text); } catch {}
  return { json, text, content: res.content ?? [] };
}

let passed = 0;
const failures = [];
async function step(label, fn) {
  try {
    await fn();
    passed++;
    console.log(`PASS  ${label}`);
  } catch (err) {
    failures.push({ label, error: err.message });
    console.log(`FAIL  ${label}: ${err.message}`);
  }
}
function assert(cond, msg) {
  if (!cond) throw new Error(msg);
}

// ---- wait for editor bridge ----
console.log("Waiting for Flax Editor bridge...");
await request("initialize", { protocolVersion: "2024-11-05", capabilities: {}, clientInfo: { name: "e2e", version: "1.0" } });
notify("notifications/initialized", {});

let ping = null;
const deadline = Date.now() + 240000;
while (Date.now() < deadline) {
  try {
    const r = await callTool("flax_ping", {}, 8000);
    ping = r.json;
    break;
  } catch {
    await sleep(2000);
  }
}
if (!ping) {
  console.error("Editor bridge never became reachable. Is Flax Editor open with the plugin loaded?");
  console.error(stderr);
  child.kill();
  process.exit(1);
}
console.log(`Bridge reachable: project=${ping.projectName} engine=${ping.engineVersion}\n`);

// Fresh editor sessions may start with no scene loaded: open the first scene asset found in the
// content database (GameProject.DefaultScene uses Flax guid byte order, not .NET Guid.Parse order).
{
  const { json: scenes } = await callTool("flax_list_scenes");
  if (!scenes || scenes.length === 0) {
    const { json: assets } = await callTool("flax_list_assets", { itemType: "Scene", limit: 5 });
    const sceneItem = assets.items?.[0];
    if (!sceneItem) throw new Error("No scene asset found in the project content database");
    console.log("No scene loaded - opening " + sceneItem.path);
    await callTool("flax_open_scene", { path: sceneItem.path });
    for (let i = 0; i < 30; i++) {
      await sleep(1000);
      const { json: s2 } = await callTool("flax_list_scenes");
      if (s2 && s2.length) break;
    }
  }
}

let cubeId = null;
let scriptName = "McpTestRotator";
let materialPath = "Content/MCP_TestMaterial.flax";

await step("project info", async () => {
  const { json } = await callTool("flax_project_info");
  assert(json.name && json.engineVersion, "missing project fields");
});

await step("list scenes", async () => {
  const { json } = await callTool("flax_list_scenes");
  assert(Array.isArray(json) && json.length >= 1, "no scene loaded");
});

await step("scene hierarchy", async () => {
  const { json } = await callTool("flax_scene_hierarchy", { depth: 3 });
  assert(json.tree?.length >= 1 && json.nodes > 0, "empty hierarchy");
});

await step("spawn cube", async () => {
  const { json } = await callTool("flax_spawn_actor", { type: "cube", name: "MCP_TestCube", position: { x: 0, y: 150, z: 0 } });
  cubeId = json.actor?.id;
  assert(cubeId, "no actor id returned");
});

await step("set transform", async () => {
  const { json } = await callTool("flax_set_actor_transform", { id: cubeId, rotation: { x: 0, y: 45, z: 0 }, scale: { x: 2, y: 2, z: 2 } });
  assert(json.transform, "no transform returned");
});

await step("get actor", async () => {
  const { json } = await callTool("flax_get_actor", { id: cubeId });
  assert(json.name === "MCP_TestCube", "wrong name");
  assert(Math.abs(json.transform.scale.x - 2) < 0.01, "scale not applied");
});

await step("find actors", async () => {
  const { json } = await callTool("flax_find_actors", { name: "MCP_Test" });
  assert(json.actors?.some((a) => a.id === cubeId), "cube not found");
});

await step("list components", async () => {
  const { json } = await callTool("flax_list_components", { actorId: cubeId });
  assert(json.components?.some((c) => c.type?.includes("BoxCollider")), "no BoxCollider on cube");
});

await step("set component property", async () => {
  const { json } = await callTool("flax_set_component_property", { actorId: cubeId, component: "BoxCollider", property: "IsTrigger", value: true });
  assert(json.value === true, "IsTrigger not set");
  await callTool("flax_set_component_property", { actorId: cubeId, component: "BoxCollider", property: "IsTrigger", value: false });
});

await step("raycast hits cube", async () => {
  const { json } = await callTool("flax_raycast", { origin: { x: 0, y: 600, z: 0 }, direction: { x: 0, y: -1, z: 0 }, maxDistance: 2000 });
  assert(json.hit === true, "raycast missed");
});

await step("spawn + undo", async () => {
  const { json } = await callTool("flax_spawn_actor", { type: "empty", name: "MCP_UndoProbe" });
  const probeId = json.actor.id;
  await callTool("flax_undo");
  const { json: found } = await callTool("flax_find_actors", { name: "MCP_UndoProbe" });
  assert(!found.actors?.some((a) => a.id === probeId), "undo did not remove the spawned probe");
});

await step("generic static property", async () => {
  const { json } = await callTool("flax_get_property", { type: "FlaxEngine.Physics", property: "Gravity" });
  assert(json.value && typeof json.value.y === "number", "gravity not readable");
});

await step("generic method call", async () => {
  const { json } = await callTool("flax_call_method", { type: "FlaxEngine.Level", method: "GetLayerName", args: [0] });
  assert(typeof json.result === "string", "GetLayerName failed");
});

await step("type discovery", async () => {
  const { json } = await callTool("flax_list_types", { nameContains: "Collider", baseType: "FlaxEngine.Actor", limit: 50 });
  assert(json.types?.some((t) => t.type === "FlaxEngine.BoxCollider"), "BoxCollider not listed");
});

await step("type info", async () => {
  const { json } = await callTool("flax_type_info", { type: "FlaxEngine.PointLight" });
  assert(json.properties?.some((p) => p.name === "Radius"), "PointLight.Radius not listed");
});

await step("execute C# code", async () => {
  const { json } = await callTool("flax_execute_csharp", { code: 'var a = Level.FindActor("MCP_TestCube"); return a.Position.Y;' }, 180000);
  assert(Math.abs(json.result - 150) < 0.01, `unexpected Y: ${json.result}`);
});

await step("create + compile script", async () => {
  await callTool("flax_create_script", { name: scriptName, template: "rotator", compile: false });
  const { json } = await callTool("flax_compile_scripts", { waitSeconds: 180 }, 200000);
  assert(json.lastResultSuccess === true || json.lastCompilationFailed === false, `compilation failed: ${JSON.stringify(json)}`);
});

await step("attach script", async () => {
  const { json } = await callTool("flax_add_script", { id: cubeId, script: scriptName, properties: { Speed: 120 } });
  assert(json.type?.includes(scriptName), "script not attached");
});

await step("create material asset", async () => {
  const { json } = await callTool("flax_create_asset", { type: "Material", path: materialPath });
  assert(json.id, "material not created");
});

await step("assign material", async () => {
  const { json } = await callTool("flax_assign_material", { actorId: cubeId, material: materialPath });
  assert(json.assigned === true, "material not assigned");
});

await step("list assets", async () => {
  const { json } = await callTool("flax_list_assets", { limit: 30 });
  assert(json.items?.length > 0, "no assets listed");
});

await step("config targets + per-app export", async () => {
  const fs = await import("node:fs");
  const { json: targets } = await callTool("flax_config_targets");
  assert(Array.isArray(targets) && targets.length >= 8, "config targets missing");
  for (const app of ["vscode", "claude-code", "qwen"]) {
    const { json: exp } = await callTool("flax_install_config", { app, path: `Cache/mcp-cfg-${app}.json` });
    const content = JSON.parse(fs.readFileSync(exp.path, "utf8"));
    const rootKey = app === "vscode" ? "servers" : "mcpServers";
    assert(content[rootKey]?.flax?.command === "node", `bad config for ${app}: ${JSON.stringify(content)}`);
    fs.unlinkSync(exp.path);
  }
});

await step("editor state", async () => {
  const { json } = await callTool("flax_editor_state");
  assert(typeof json.isPlayMode === "boolean", "no play mode flag");
});

await step("screenshot returns image", async () => {
  const { json, content } = await callTool("flax_screenshot", { mode: "viewport" }, 60000);
  assert(json.path && json.sizeBytes > 0, "no screenshot file");
  assert(content.some((c) => c.type === "image"), "no image content returned");
});

await step("logs captured", async () => {
  const { json } = await callTool("flax_get_logs", { count: 30 });
  assert(Array.isArray(json) && json.length > 0, "no logs captured");
});

await step("input axis readable", async () => {
  const { json } = await callTool("flax_input_axis", { name: "Horizontal" });
  assert(typeof json.value === "number", "axis not readable");
});

// ---- cleanup (scene is NOT saved, so actor changes vanish; assets/scripts are removed) ----
await step("cleanup: remove script from cube", async () => {
  await callTool("flax_remove_script", { id: cubeId, script: scriptName });
});

await step("cleanup: delete cube", async () => {
  await callTool("flax_delete_actor", { id: cubeId });
});

await step("undo restores cube", async () => {
  await callTool("flax_undo");
  const { json } = await callTool("flax_find_actors", { name: "MCP_TestCube" });
  assert(json.actors?.length >= 1, "undo did not restore the cube");
  cubeId = json.actors[0].id;
  await callTool("flax_delete_actor", { id: cubeId });
});

await step("cleanup: delete script file + recompile", async () => {
  await callTool("flax_delete_script", { name: scriptName });
  const { json } = await callTool("flax_compile_scripts", { waitSeconds: 180 }, 200000);
  assert(json.lastResultSuccess === true || json.lastCompilationFailed === false, `recompilation failed: ${JSON.stringify(json)}`);
});

await step("cleanup: delete material", async () => {
  await callTool("flax_delete_asset", { path: materialPath });
});

console.log(`\n${passed} passed, ${failures.length} failed`);
if (failures.length) {
  console.log(JSON.stringify(failures, null, 2));
}
child.kill();
process.exit(failures.length ? 1 : 0);