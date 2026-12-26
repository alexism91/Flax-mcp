#!/usr/bin/env node
/**
 * Deep subsystems E2E: materials/Visject graphs, rig/skeleton, particles, terrain,
 * foliage, UI, navigation, scene info, physics casts. Requires a running Flax Editor
 * with the FlaxMCP plugin (see e2e.mjs for the base flow).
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
function request(method, params, timeoutMs = 90000) {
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
const notify = (m, p) => child.stdin.write(JSON.stringify({ jsonrpc: "2.0", method: m, params: p }) + "\n");
async function callTool(name, args = {}, timeoutMs = 90000) {
  const res = await request("tools/call", { name, arguments: args }, timeoutMs);
  const text = res.content?.find((c) => c.type === "text")?.text ?? "";
  if (res.isError) throw new Error(`${name}: ${text}`);
  let json = null;
  try { json = JSON.parse(text); } catch {}
  return { json, text };
}
let passed = 0, skipped = 0;
const failures = [];
async function step(label, fn) {
  try {
    const r = await fn();
    if (r === "skip") {
      skipped++;
      console.log(`SKIP  ${label}`);
    } else {
      passed++;
      console.log(`PASS  ${label}`);
    }
  } catch (err) {
    failures.push({ label, error: err.message });
    console.log(`FAIL  ${label}: ${err.message}`);
  }
}
const assert = (c, m) => {
  if (!c) throw new Error(m);
};

await request("initialize", { protocolVersion: "2024-11-05", capabilities: {}, clientInfo: { name: "e2e-deep", version: "1.0" } });
notify("notifications/initialized", {});
try {
  await callTool("flax_ping", {}, 8000);
} catch {
  console.error("Editor bridge not reachable.");
  child.kill();
  process.exit(1);
}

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
      await new Promise((r) => setTimeout(r, 1000));
      const { json: s2 } = await callTool("flax_list_scenes");
      if (s2 && s2.length) break;
    }
  }
}

// The scene edits made below are dropped at the end, unless the scene already held unsaved work.
const { json: initialScenes } = await callTool("flax_list_scenes");
const wasEdited = initialScenes.some((s) => s.isEdited);

const matPath = "Content/MCP_DeepMat.flax";
const instPath = "Content/MCP_DeepMatInst.flax";
const skinnedPath = "Content/MCP_DeepSkinned.flax";
const psPath = "Content/MCP_DeepParticles.flax";
const ids = {};

await step("create material", async () => {
  const { json } = await callTool("flax_create_asset", { type: "Material", path: matPath });
  assert(json.id, "material not created");
});

await step("material info", async () => {
  const { json: info } = await callTool("flax_material_info", { material: matPath });
  assert(info.Domain && info.BlendMode && info.ShadingModel, "info fields missing");
});

await step("material instance", async () => {
  const { json } = await callTool("flax_material_create_instance", { baseMaterial: matPath, path: instPath });
  assert(json.id, "instance not created");
  const { json: params } = await callTool("flax_material_parameters", { material: instPath });
  assert(Array.isArray(params.parameters), "no parameters array");
});

let getterArch = null;
await step("visject inspect", async () => {
  const { json } = await callTool("flax_visject_inspect", { asset: matPath });
  assert(json.nodes?.length >= 1, "no nodes in default material surface");
  ids.mainNode = json.nodes[0].id;
  ids.mainInputs = json.nodes[0].boxes.filter((b) => !b.isOutput).map((b) => b.id);
  const { json: arch } = await callTool("flax_visject_parameter_archetype", { asset: matPath });
  getterArch = arch;
  assert(getterArch && typeof getterArch.type === "number" && getterArch.group >= 0, "getter archetype not discovered");
});

let getterNode = null;
let paramGuid = null;
await step("visject add parameter", async () => {
  const { json } = await callTool("flax_visject_add_parameter", { asset: matPath, name: "McpParam", type: "Float", x: -400, y: 0 });
  paramGuid = json.parameterId;
  getterNode = json.node?.id;
  assert(paramGuid && typeof getterNode === "number", "parameter/getter node not created");
});

await step("visject set node value", async () => {
  const { json } = await callTool("flax_visject_set_node_value", { asset: matPath, node: getterNode, index: 0, value: paramGuid });
  assert(json.value === paramGuid, `value roundtrip failed: ${JSON.stringify(json)}`);
});

await step("visject connect", async () => {
  const { json } = await callTool("flax_visject_inspect", { asset: matPath });
  const getter = json.nodes.find((n) => n.id === getterNode);
  const outBox = getter.boxes.find((b) => b.isOutput);
  assert(outBox, "getter has no output box");
  let connected = false;
  for (const input of ids.mainInputs) {
    try {
      await callTool("flax_visject_connect", { asset: matPath, fromNode: getterNode, fromBox: outBox.id, toNode: ids.mainNode, toBox: input });
      connected = true;
      break;
    } catch {}
  }
  assert(connected, "could not connect getter to any main node input");
});

await step("visject save + parameters", async () => {
  await callTool("flax_visject_save", { asset: matPath });
  const { json } = await callTool("flax_material_parameters", { material: matPath });
  assert(json.parameters.some((p) => p.name === "McpParam"), `parameter not exposed: ${JSON.stringify(json.parameters.map((p) => p.name))}`);
});

await step("visject delete node", async () => {
  await callTool("flax_visject_delete_node", { asset: matPath, node: getterNode });
  await callTool("flax_visject_save", { asset: matPath });
  const { json } = await callTool("flax_visject_inspect", { asset: matPath });
  assert(!json.nodes.some((n) => n.id === getterNode), "node not deleted");
});

await step("rig bones + transforms", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "animatedModel", name: "MCP_DeepRig" });
  ids.rig = spawn.actor.id;
  // Build an in-memory skinned model with a 2-bone skeleton and assign it (no asset file needed).
  const { json: built } = await callTool("flax_execute_csharp", {
    code: `
var actor = Level.FindActor("MCP_DeepRig");
var model = actor as AnimatedModel ?? actor.GetChild<AnimatedModel>();
var skinned = Content.CreateVirtualAsset<SkinnedModel>();
var nodes = new SkeletonNode[2];
nodes[0] = new SkeletonNode { Name = "Root", ParentIndex = -1, LocalTransform = Transform.Identity };
nodes[1] = new SkeletonNode { Name = "Child", ParentIndex = 0, LocalTransform = new Transform(new Vector3(0, 100, 0)) };
var bones = new SkeletonBone[2];
bones[0] = new SkeletonBone { NodeIndex = 0, ParentIndex = -1, LocalTransform = Transform.Identity, OffsetMatrix = Matrix.Identity };
bones[1] = new SkeletonBone { NodeIndex = 1, ParentIndex = 0, LocalTransform = new Transform(new Vector3(0, 100, 0)), OffsetMatrix = Matrix.Identity };
skinned.SetupSkeleton(nodes, bones, true);
skinned.SetupLODs(new int[] { 0 });
model.SkinnedModel = skinned;
return model.SkinnedModel != null;
`,
  });
  assert(built?.result === true, "virtual skinned model not assigned");
  const { json: bones } = await callTool("flax_rig_bones", { actorId: ids.rig });
  assert(bones.nodes?.length === 2, `expected 2 nodes, got ${bones.nodes?.length}`);
  const { json: tr } = await callTool("flax_rig_bone_transform", { actorId: ids.rig, bone: "Child" });
  assert(Math.abs(tr.transform[13] - 100) < 0.01, `bone Y translation expected 100, got ${tr.transform[13]}`);
  const moved = [...tr.transform];
  moved[13] = 250;
  await callTool("flax_rig_set_bone_transform", { actorId: ids.rig, bone: "Child", transform: moved });
  const { json: tr2 } = await callTool("flax_rig_bone_transform", { actorId: ids.rig, bone: "Child" });
  assert(Math.abs(tr2.transform[13] - 250) < 0.01, "bone transform not applied");
  const { json: bs } = await callTool("flax_blend_shapes", { actorId: ids.rig });
  assert(Array.isArray(bs), "blend shapes not an array");
  const { json: ap } = await callTool("flax_anim_parameters", { actorId: ids.rig });
  assert(Array.isArray(ap.parameters), "anim parameters not an array");
});

await step("particles system + effect", async () => {
  await callTool("flax_create_asset", { type: "ParticleSystem", path: psPath });
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "particleEffect", name: "MCP_DeepFx" });
  ids.fx = spawn.actor.id;
  await callTool("flax_set_component_property", { actorId: ids.fx, component: "ParticleEffect", property: "ParticleSystem", value: psPath });
  const { json: info } = await callTool("flax_particles_info", { actorId: ids.fx });
  assert(info.particleSystem?.includes("MCP_DeepParticles"), "particle system not assigned");
  const { json: params } = await callTool("flax_particles_parameters", { actorId: ids.fx });
  assert(Array.isArray(params.parameters), "parameters not an array");
  await callTool("flax_particles_spawn", { actorId: ids.fx, count: 5 });
  await callTool("flax_particles_play", { actorId: ids.fx });
  await callTool("flax_particles_stop", { actorId: ids.fx });
});

await step("terrain setup + heightmap", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "terrain", name: "MCP_DeepTerrain" });
  ids.terrain = spawn.actor.id;
  await callTool("flax_terrain_setup", { actorId: ids.terrain, lodCount: 2, chunkSize: 63, patchesX: 1, patchesZ: 1 });
  const { json: info } = await callTool("flax_terrain_info", { actorId: ids.terrain });
  assert(info.patchesCount === 1, `patches: ${info.patchesCount}`);
  const n = info.heightmapSize;
  const heights = new Array(n * n).fill(10);
  const { json: up } = await callTool("flax_terrain_heightmap", { actorId: ids.terrain, patchX: 0, patchZ: 0, heights });
  assert(up.updated === true && up.samples === n * n, "heightmap not uploaded");
});

await step("foliage type", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "foliage", name: "MCP_DeepFoliage" });
  ids.foliage = spawn.actor.id;
  const { json: added } = await callTool("flax_foliage_add_type", { actorId: ids.foliage, model: "Editor/Primitives/Cube.flax" });
  assert(added.foliageTypesCount >= 1, "foliage type not added");
  const { json: info } = await callTool("flax_foliage_info", { actorId: ids.foliage });
  assert(info.foliageTypesCount >= 1, "foliage info missing types");
  await callTool("flax_foliage_clear", { actorId: ids.foliage });
});

await step("ui tree", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "uiCanvas", name: "MCP_DeepUI" });
  ids.ui = spawn.actor.id;
  const { json: tree } = await callTool("flax_ui_tree", { actorId: ids.ui });
  assert(tree.type === "CanvasRootControl", `unexpected root: ${tree.type}`);
});

await step("nav info", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "navMesh", name: "MCP_DeepNav" });
  ids.nav = spawn.actor.id;
  const { json: info } = await callTool("flax_nav_info", { actorId: ids.nav });
  assert(info.properties, "no nav properties");
});

await step("scene info", async () => {
  const { json } = await callTool("flax_scene_info", {});
  assert(json.id && json.lightmapSettings, "scene info incomplete");
});

await step("physics casts", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "cube", name: "MCP_DeepCube", position: { x: 0, y: 100, z: 0 } });
  ids.cube = spawn.actor.id;
  const { json: line } = await callTool("flax_line_cast", { start: { x: 0, y: 500, z: 0 }, end: { x: 0, y: -500, z: 0 } });
  assert(line.hit === true, "line cast missed cube");
  const { json: sphere } = await callTool("flax_sphere_cast", { center: { x: 0, y: 500, z: 0 }, radius: 25, direction: { x: 0, y: -1, z: 0 } });
  assert(sphere.hit === true, "sphere cast missed cube");
  const { json: box } = await callTool("flax_box_cast", { center: { x: 0, y: 500, z: 0 }, halfExtents: { x: 25, y: 25, z: 25 }, direction: { x: 0, y: -1, z: 0 } });
  assert(box.hit === true, "box cast missed cube");
  const { json: overlap } = await callTool("flax_overlap_box", { center: { x: 0, y: 100, z: 0 }, halfExtents: { x: 200, y: 200, z: 200 } });
  assert(overlap.count >= 1, "overlap box found nothing");
});

await step("scene animation player", async () => {
  const { json: spawn } = await callTool("flax_spawn_actor", { type: "empty", name: "MCP_DeepSceneAnim" });
  ids.sa = spawn.actor.id;
  await callTool("flax_add_component", { actorId: ids.sa, type: "SceneAnimationPlayer" });
  await callTool("flax_scene_animation_play", { actorId: ids.sa });
  await callTool("flax_scene_animation_pause", { actorId: ids.sa });
  await callTool("flax_scene_animation_stop", { actorId: ids.sa });
});

// ---- cleanup ----
await step("cleanup actors", async () => {
  for (const key of ["rig", "fx", "terrain", "foliage", "ui", "nav", "cube", "sa"]) {
    if (!ids[key]) continue;
    try {
      await callTool("flax_delete_actor", { id: ids[key] });
    } catch (err) {
      if (!/not found/i.test(err.message)) throw err;
    }
  }
});

await step("cleanup scene edits", async () => {
  if (wasEdited) return "skip";
  await callTool("flax_reload_scenes");
});

await step("cleanup assets", async () => {
  for (const p of [instPath, matPath, psPath]) {
    try {
      await callTool("flax_delete_asset", { path: p });
    } catch {}
  }
});

console.log(`\n${passed} passed, ${skipped} skipped, ${failures.length} failed`);
if (failures.length) console.log(JSON.stringify(failures, null, 2));
child.kill();
process.exit(failures.length ? 1 : 0);