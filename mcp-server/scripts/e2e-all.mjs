#!/usr/bin/env node
/**
 * Exhaustive per-tool test: calls EVERY tool exposed by the MCP server against a running
 * Flax Editor with the FlaxMCP plugin, with safe arguments and full cleanup.
 * Produces a coverage matrix (pass / warn / fail) and fails if any tool is uncovered or failing.
 *
 * "warn" = tool exercised but the engine legitimately refuses the operation in this context
 * (e.g. playing audio without a clip); reported, not counted as a tool defect.
 *
 * Usage: node scripts/e2e-all.mjs
 */
import { spawn } from "node:child_process";
import fs from "node:fs";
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
function request(method, params, timeoutMs = 120000) {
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
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const results = new Map(); // tool -> {statuses[], detail}
function record(name, status, detail = "") {
  const prev = results.get(name) ?? { statuses: [], detail: "" };
  prev.statuses.push(status);
  if (status !== "pass" && detail) prev.detail = detail;
  results.set(name, prev);
  const tag = status.toUpperCase().padEnd(4);
  console.log(`${tag} ${name}${detail ? " - " + detail.slice(0, 160) : ""}`);
}
function finalStatus(r) {
  if (r.statuses.includes("fail")) return "fail";
  if (r.statuses.includes("pass")) return "pass";
  return "warn";
}

async function call(name, args = {}, timeoutMs = 120000) {
  const res = await request("tools/call", { name, arguments: args }, timeoutMs);
  const text = res.content?.find((c) => c.type === "text")?.text ?? "";
  if (res.isError) throw new Error(text);
  let json = null;
  try { json = JSON.parse(text); } catch {}
  return { json, text, content: res.content ?? [] };
}

/** Waits for the end of any script compilation and returns the number of compilations done so far. */
async function compilationsDone() {
  for (let i = 0; i < 120; i++) {
    try {
      const { json } = await call("flax_compile_status", {}, 15000);
      if (!json.isCompiling) return json.compilationsCount;
    } catch {} // the bridge restarts during a reload
    await sleep(500);
  }
  throw new Error("The editor is still compiling the scripts.");
}
let compilations = 0;

/**
 * Same as call(), but survives a script reload started by the editor itself: it recompiles sources marked as
 * dirty when its window regains the focus, which breaks the command running at that moment. Retries once, and
 * only if a compilation really happened, so a genuine failure is still reported.
 */
async function stableCall(name, args, timeoutMs) {
  try {
    const r = await call(name, args, timeoutMs);
    if (name === "flax_compile_scripts") compilations = await compilationsDone();
    return r;
  } catch (err) {
    const done = await compilationsDone();
    if (done === compilations) throw err;
    compilations = done;
    console.log(`RETRY ${name} - the editor reloaded the scripts meanwhile (${err.message.split("\n")[0].slice(0, 100)})`);
    return call(name, args, timeoutMs);
  }
}

/** Call a tool expecting success. */
async function ok(name, args = {}, timeoutMs = 120000) {
  try {
    const r = await stableCall(name, args, timeoutMs);
    record(name, "pass");
    return r;
  } catch (err) {
    record(name, "fail", err.message);
    throw err;
  }
}

/** Call a tool tolerating a clean engine refusal (recorded as warn). */
async function maybe(name, args = {}, timeoutMs = 120000) {
  try {
    const r = await stableCall(name, args, timeoutMs);
    record(name, "pass");
    return r;
  } catch (err) {
    record(name, "warn", err.message);
    return { json: null, text: err.message, content: [] };
  }
}

/** Call a tool expecting a clean refusal: succeeding, or failing for another reason, is a defect. */
async function refused(name, args, pattern) {
  let message = null;
  try {
    await stableCall(name, args);
  } catch (err) {
    message = err.message;
  }
  if (message != null && pattern.test(message)) return record(name, "pass", "refused as expected");
  record(name, "fail", message == null ? "should have been refused: " + JSON.stringify(args) : message);
}

/** Runs one group of tools. A failure skips the rest of the group only, not the following groups. */
const aborted = [];
async function section(label, fn) {
  try {
    await fn();
  } catch (err) {
    aborted.push(label);
    console.error(`\nSection "${label}" aborted: ${err.message}\n`);
  }
}

const assert = (c, m) => {
  if (!c) throw new Error(m);
};

await request("initialize", { protocolVersion: "2024-11-05", capabilities: {}, clientInfo: { name: "e2e-all", version: "1.0" } });
notify("notifications/initialized", {});
const { tools } = await request("tools/list", {});
const allTools = tools.map((t) => t.name);
console.log(`Tools exposed: ${allTools.length}\n`);

// bridge up + scene loaded
try {
  await call("flax_ping", {}, 8000);
} catch {
  console.error("Editor bridge not reachable.");
  child.kill();
  process.exit(1);
}
{
  const { json: scenes } = await call("flax_list_scenes");
  if (!scenes || scenes.length === 0) {
    const { json: assets } = await call("flax_list_assets", { itemType: "Scene", limit: 5 });
    await call("flax_open_scene", { path: assets.items[0].path });
    for (let i = 0; i < 30; i++) {
      await sleep(1000);
      const { json: s2 } = await call("flax_list_scenes");
      if (s2 && s2.length) break;
    }
  }
}

{
  const { json: scenes } = await call("flax_list_scenes");
  const edited = (scenes ?? []).filter((s) => s.isEdited).map((s) => s.name);
  if (edited.length) {
    console.error(`Unsaved changes in: ${edited.join(", ")}. This test discards them: save or reload the scene first.`);
    child.kill();
    process.exit(1);
  }
}

compilations = await compilationsDone();

const P = "Content/MCP_All";
const ids = {};
const tmpFiles = [];

// ---- pre-clean leftovers from previously aborted runs ----
for (const p of [P + "Mat.flax", P + "MatInst.flax", P + "Anim.flax", P + "Particles.flax", P + "Prefab.prefab", P + "Scene.scene", P + "Imported.flax", P + "VisScript.flax"]) {
  await maybe("flax_delete_asset", { path: p });
}
await maybe("flax_delete_script", { name: "MCP_AllScript" });
{
  const { json: found } = await call("flax_find_actors", { name: "MCP_All", limit: 300 });
  for (const a of found?.actors ?? []) await maybe("flax_delete_actor", { id: a.id });
}

try {
  await section("A. diagnostic & admin reads", async () => {
  await ok("flax_ping");
  await ok("flax_project_info");
  await ok("flax_editor_state");
  await ok("flax_list_scenes");
  await ok("flax_config_targets");
  await ok("flax_server_status");
  });

  await section("B. server lifecycle", async () => {
  await ok("flax_server_start");
  await ok("flax_server_status");
  await ok("flax_server_stop");
  });

  await section("C. generic API", async () => {
  await ok("flax_list_types", { nameContains: "Collider", baseType: "FlaxEngine.Actor", limit: 20 });
  await ok("flax_type_info", { type: "FlaxEngine.PointLight" });
  await ok("flax_get_property", { type: "FlaxEngine.Time", property: "TimeScale" });
  await ok("flax_set_property", { type: "FlaxEngine.Time", property: "TimeScale", value: 1 });
  await ok("flax_call_method", { type: "FlaxEngine.Level", method: "GetLayerName", args: [0] });
  {
    const { json } = await ok("flax_create_object", { type: "FlaxEngine.EmptyActor" });
    ids.looseObject = json.id;
  }
  {
    const { json } = await ok("flax_create_virtual_asset", { type: "FlaxEngine.MaterialInstance" });
    ids.virtualAsset = json.id;
  }
  await ok("flax_execute_csharp", { code: "return Level.ScenesCount;" });
  });

  await section("D. actor lifecycle", async () => {
  {
    const { json } = await ok("flax_spawn_actor", { type: "cube", name: "MCP_AllCube", position: { x: 0, y: 150, z: 0 } });
    ids.cube = json.actor.id;
  }
  await ok("flax_get_actor", { id: ids.cube, includeBounds: true });
  await ok("flax_find_actors", { name: "MCP_All" });
  await ok("flax_set_actor_transform", { id: ids.cube, rotation: { x: 0, y: 30, z: 0 }, scale: { x: 1, y: 1, z: 1 } });
  await ok("flax_rename_actor", { id: ids.cube, name: "MCP_AllCubeRenamed" });
  await ok("flax_undo");
  await ok("flax_redo");
  {
    const { json } = await ok("flax_duplicate_actor", { id: ids.cube, name: "MCP_AllDup" });
    ids.dup = json.id;
  }
  await ok("flax_reparent_actor", { id: ids.dup, parent: ids.cube });
  await ok("flax_set_actor_active", { id: ids.dup, active: false });
  await ok("flax_set_actor_active", { id: ids.dup, active: true });
  await ok("flax_set_actor_property", { id: ids.cube, property: "IsActive", value: true });
  await ok("flax_get_actor_property", { id: ids.cube, property: "IsActive" });
  await ok("flax_get_actor_property", { id: ids.cube });
  await ok("flax_look_at", { id: ids.cube, target: { x: 0, y: 0, z: 0 } });
  await ok("flax_focus_actor", { id: ids.cube });
  await ok("flax_select_actor", { id: ids.cube });
  await ok("flax_get_selection");
  {
    const { json: tagsSettings } = await ok("flax_settings_get", { name: "LayersAndTags" });
    const tagName = tagsSettings?.data?.Tags?.[0];
    if (tagName) await ok("flax_call_method", { target: ids.cube, method: "HasTag", args: [tagName] });
    else await ok("flax_call_method", { target: ids.cube, method: "ToString", args: [] });
  }
  {
    const { json } = await ok("flax_add_component", { actorId: ids.cube, type: "PointLight", properties: { Radius: 500 } });
    ids.light = json.id;
  }
  await ok("flax_list_components", { actorId: ids.cube });
  await ok("flax_set_component_property", { actorId: ids.cube, component: "PointLight", property: "Radius", value: 800 });
  await ok("flax_get_component_property", { actorId: ids.cube, component: "PointLight", property: "Radius" });
  await ok("flax_get_component_property", { actorId: ids.cube, component: "PointLight" });
  await ok("flax_remove_component", { actorId: ids.cube, component: ids.light });
  });

  await section("E. every spawn preset", async () => {
  const presets = ["empty", "sphere", "plane", "cylinder", "capsule", "cone", "pointLight", "spotLight",
    "directionalLight", "camera", "sky", "skybox", "decal", "particleEffect", "textRender", "uiCanvas",
    "audioSource", "rigidBody", "boxCollider", "sphereCollider", "capsuleCollider", "meshCollider",
    "characterController", "environmentProbe", "postFxVolume", "animatedModel", "terrain", "foliage",
    "spline", "navMesh"];
  for (const preset of presets) {
    try {
      const { json } = await call("flax_spawn_actor", { type: preset, name: "MCP_AllPreset_" + preset });
      record("flax_spawn_actor", "pass", `preset ${preset}`);
      await call("flax_delete_actor", { id: json.actor.id });
    } catch (err) {
      record("flax_spawn_actor", "warn", `preset ${preset}: ${err.message}`);
    }
  }
  await ok("flax_delete_actor", { id: ids.dup });
  });

  await section("F. physics", async () => {
  await ok("flax_raycast", { origin: { x: 0, y: 600, z: 0 }, direction: { x: 0, y: -1, z: 0 } });
  await ok("flax_sphere_cast", { center: { x: 0, y: 600, z: 0 }, radius: 25, direction: { x: 0, y: -1, z: 0 } });
  await ok("flax_box_cast", { center: { x: 0, y: 600, z: 0 }, halfExtents: { x: 25, y: 25, z: 25 }, direction: { x: 0, y: -1, z: 0 } });
  await ok("flax_line_cast", { start: { x: 0, y: 600, z: 0 }, end: { x: 0, y: -600, z: 0 } });
  await ok("flax_overlap_box", { center: { x: 0, y: 150, z: 0 }, halfExtents: { x: 300, y: 300, z: 300 } });
  await ok("flax_overlap_sphere", { center: { x: 0, y: 150, z: 0 }, radius: 300 });
  await ok("flax_set_gravity", { gravity: { x: 0, y: -981, z: 0 } });
  {
    const { json } = await ok("flax_spawn_actor", { type: "rigidBody", name: "MCP_AllBody" });
    ids.body = json.actor.id;
    await ok("flax_add_component", { actorId: ids.body, type: "BoxCollider" });
    await ok("flax_add_force", { actorId: ids.body, force: { x: 0, y: 100, z: 0 } });
    await ok("flax_add_torque", { actorId: ids.body, torque: { x: 0, y: 10, z: 0 } });
    await ok("flax_delete_actor", { id: ids.body });
  }
  });

  await section("G. scripts", async () => {
  await ok("flax_create_script", { name: "MCP_AllScript", template: "rotator", compile: false, overwrite: true });
  await ok("flax_compile_scripts", { waitSeconds: 180 }, 200000);
  await ok("flax_compile_status");
  await ok("flax_list_scripts");
  await ok("flax_read_script", { name: "MCP_AllScript" });
  await ok("flax_update_script", { name: "MCP_AllScript", content: "using FlaxEngine;\n\npublic class MCP_AllScript : Script\n{\n    public float Speed = 45.0f;\n\n    public override void OnUpdate()\n    {\n        Actor.LocalEulerAngles += new Float3(0, Speed * Time.DeltaTime, 0);\n    }\n}\n", compile: false });
  await ok("flax_compile_scripts", { waitSeconds: 180 }, 200000);
  await ok("flax_add_script", { id: ids.cube, script: "MCP_AllScript", properties: { Speed: 90 } });
  await ok("flax_remove_script", { id: ids.cube, script: "MCP_AllScript" });
  await ok("flax_delete_script", { name: "MCP_AllScript" });
  await ok("flax_compile_scripts", { waitSeconds: 180 }, 200000);
  });

  await section("H. materials & Visject", async () => {
  await ok("flax_create_asset", { type: "Material", path: P + "Mat.flax" });
  await ok("flax_material_info", { material: P + "Mat.flax" });
  {
    const { json } = await ok("flax_visject_inspect", { asset: P + "Mat.flax" });
    ids.mainNode = json.nodes[0].id;
    // The parameter is a Float: the first input of the node is the material layer, which cannot take it.
    ids.mainInput = json.nodes[0].boxes.find((b) => !b.isOutput && !b.disabled && b.type === "Float")?.id;
    ids.layerInput = json.nodes[0].boxes.find((b) => !b.isOutput && b.type === "Material")?.id;
  }
  {
    const { json } = await ok("flax_visject_parameter_archetype", { asset: P + "Mat.flax" });
    ids.arch = json;
  }
  {
    const { json } = await ok("flax_visject_add_parameter", { asset: P + "Mat.flax", name: "AllParam", type: "Float" });
    ids.paramGuid = json.parameterId;
    ids.getterNode = json.node.id;
    const { json: insp } = await ok("flax_visject_inspect", { asset: P + "Mat.flax" });
    const getter = insp.nodes.find((n) => n.id === ids.getterNode);
    ids.getterOut = getter.boxes.find((b) => b.isOutput)?.id ?? 0;
  }
  await ok("flax_visject_set_node_value", { asset: P + "Mat.flax", node: ids.getterNode, index: 0, value: ids.paramGuid });
  {
    const { json } = await ok("flax_visject_add_node", { asset: P + "Mat.flax", group: ids.arch.group, type: ids.arch.type, x: -600, y: 100, values: [ids.paramGuid] });
    ids.extraNode = json.id;
  }
  await ok("flax_visject_connect", { asset: P + "Mat.flax", fromNode: ids.getterNode, fromBox: ids.getterOut, toNode: ids.mainNode, toBox: ids.mainInput });
  if (ids.layerInput != null) {
    await refused("flax_visject_connect", { asset: P + "Mat.flax", fromNode: ids.getterNode, fromBox: ids.getterOut, toNode: ids.mainNode, toBox: ids.layerInput }, /not compatible/);
  }
  await ok("flax_visject_save", { asset: P + "Mat.flax" });
  await ok("flax_material_parameters", { material: P + "Mat.flax" });
  await ok("flax_material_get_parameter", { material: P + "Mat.flax", name: "AllParam" });
  await ok("flax_material_create_instance", { baseMaterial: P + "Mat.flax", path: P + "MatInst.flax" });
  await ok("flax_set_material_parameter", { material: P + "MatInst.flax", name: "AllParam", value: 2.5 });
  await ok("flax_assign_material", { actorId: ids.cube, material: P + "MatInst.flax" });
  await ok("flax_visject_delete_node", { asset: P + "Mat.flax", node: ids.extraNode });
  await ok("flax_visject_save", { asset: P + "Mat.flax" });
  });

  await section("I. rig / animation", async () => {
  {
    const { json } = await ok("flax_spawn_actor", { type: "animatedModel", name: "MCP_AllRig" });
    ids.rig = json.actor.id;
    await ok("flax_execute_csharp", {
      code: `
var actor = Level.FindActor("MCP_AllRig");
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
return true;
`,
    });
  }
  await ok("flax_rig_bones", { actorId: ids.rig });
  {
    const { json } = await ok("flax_rig_bone_transform", { actorId: ids.rig, bone: "Child" });
    const moved = [...json.transform];
    moved[13] = 200;
    await ok("flax_rig_set_bone_transform", { actorId: ids.rig, bone: "Child", transform: moved });
  }
  {
    const { json } = await ok("flax_spawn_actor", { type: "animatedModel", name: "MCP_AllRig2" });
    ids.rig2 = json.actor.id;
    await ok("flax_execute_csharp", {
      code: `
var a = Level.FindActor("MCP_AllRig"); var b = Level.FindActor("MCP_AllRig2");
var ma = a as AnimatedModel ?? a.GetChild<AnimatedModel>();
var mb = b as AnimatedModel ?? b.GetChild<AnimatedModel>();
mb.SkinnedModel = ma.SkinnedModel;
return true;
`,
    });
    await ok("flax_rig_master_pose", { actorId: ids.rig2, masterActorId: ids.rig });
  }
  await ok("flax_blend_shapes", { actorId: ids.rig });
  await maybe("flax_set_blend_shape", { actorId: ids.rig, name: "NoSuchShape", weight: 0.5 });
  await ok("flax_anim_parameters", { actorId: ids.rig });
  await ok("flax_anim_reset", { actorId: ids.rig });
  await ok("flax_create_asset", { type: "Animation", path: P + "Anim.flax" });
  await ok("flax_anim_info", { animation: P + "Anim.flax" });
  await maybe("flax_animation_play_slot", { actorId: ids.rig, animation: P + "Anim.flax" });
  await maybe("flax_animation_stop_slot", { actorId: ids.rig });
  await maybe("flax_animation_set_parameter", { actorId: ids.rig, name: "NoSuchParam", value: 1 });
  {
    const { json } = await ok("flax_spawn_actor", { type: "empty", name: "MCP_AllSceneAnim" });
    ids.sceneAnim = json.actor.id;
    await ok("flax_add_component", { actorId: ids.sceneAnim, type: "SceneAnimationPlayer" });
    await maybe("flax_scene_animation_play", { actorId: ids.sceneAnim });
    await maybe("flax_scene_animation_pause", { actorId: ids.sceneAnim });
    await ok("flax_scene_animation_stop", { actorId: ids.sceneAnim });
  }
  });

  await section("J. particles", async () => {
  await ok("flax_create_asset", { type: "ParticleSystem", path: P + "Particles.flax" });
  {
    const { json } = await ok("flax_spawn_actor", { type: "particleEffect", name: "MCP_AllFx" });
    ids.fx = json.actor.id;
    await ok("flax_set_component_property", { actorId: ids.fx, component: "ParticleEffect", property: "ParticleSystem", value: P + "Particles.flax" });
  }
  await ok("flax_particles_info", { actorId: ids.fx });
  await ok("flax_particles_parameters", { actorId: ids.fx });
  await ok("flax_particles_spawn", { actorId: ids.fx, count: 5 });
  await ok("flax_particles_play", { actorId: ids.fx });
  await ok("flax_particles_pause", { actorId: ids.fx });
  await ok("flax_particles_stop", { actorId: ids.fx });
  await ok("flax_particles_reset", { actorId: ids.fx });
  await refused("flax_particles_set_parameter", { actorId: ids.fx, track: "NoSuchTrack", name: "NoSuchParam", value: 1 }, /has no parameter/);
  });

  await section("K. terrain / foliage / ui / nav / scene info", async () => {
  {
    const { json } = await ok("flax_spawn_actor", { type: "terrain", name: "MCP_AllTerrain" });
    ids.terrain = json.actor.id;
    await ok("flax_terrain_setup", { actorId: ids.terrain, lodCount: 2, chunkSize: 63, patchesX: 1, patchesZ: 1 });
    const { json: info } = await ok("flax_terrain_info", { actorId: ids.terrain });
    await ok("flax_terrain_heightmap", { actorId: ids.terrain, patchX: 0, patchZ: 0, heights: new Array(info.heightmapSize * info.heightmapSize).fill(5) });
  }
  {
    const { json } = await ok("flax_spawn_actor", { type: "foliage", name: "MCP_AllFoliage" });
    ids.foliage = json.actor.id;
    await ok("flax_foliage_add_type", { actorId: ids.foliage, model: "Editor/Primitives/Cube.flax" });
    await ok("flax_foliage_info", { actorId: ids.foliage });
    await ok("flax_foliage_clear", { actorId: ids.foliage });
  }
  {
    const { json } = await ok("flax_spawn_actor", { type: "uiCanvas", name: "MCP_AllUI" });
    ids.ui = json.actor.id;
    await ok("flax_ui_tree", { actorId: ids.ui });
  }
  {
    const { json } = await ok("flax_spawn_actor", { type: "navMesh", name: "MCP_AllNav" });
    ids.nav = json.actor.id;
    await ok("flax_nav_info", { actorId: ids.nav });
  }
  await ok("flax_scene_info", {});
  });

  await section("K2. audio / settings / environment probe", async () => {
  {
    const { json } = await ok("flax_spawn_actor", { type: "audioSource", name: "MCP_AllAudio" });
    ids.audio = json.actor.id;
    await maybe("flax_audio_play", { actorId: ids.audio });
    await maybe("flax_audio_pause", { actorId: ids.audio });
    await ok("flax_audio_stop", { actorId: ids.audio });
  }
  await ok("flax_settings_get", {});
  await ok("flax_settings_get", { name: "Physics" });
  await ok("flax_settings_apply");
  {
    const { json } = await ok("flax_spawn_actor", { type: "environmentProbe", name: "MCP_AllProbe" });
    ids.probe = json.actor.id;
    await maybe("flax_bake_env_probe", { actorId: ids.probe, timeout: 2000 }, 30000);
  }
  });

  await section("K3. input", async () => {
  await ok("flax_input_axis", { name: "Horizontal" });
  {
    const { json: inputSettings } = await ok("flax_settings_get", { name: "Input" });
    const actionName = inputSettings?.data?.Actions?.[0]?.Name ?? "Jump";
    await ok("flax_input_action", { name: actionName });
  }
  await ok("flax_input_key", { key: "Spacebar", mode: "down" });
  await ok("flax_input_key", { key: "Space", mode: "down" });
  await ok("flax_input_mouse_button", { button: "Left", mode: "down" });
  await ok("flax_input_mouse_position");
  });

  await section("L. prefabs", async () => {
  {
    // The .flax suffix must be converted: the engine only loads .prefab files.
    const { json } = await ok("flax_create_prefab", { id: ids.cube, path: P + "Prefab.flax" });
    assert(json.path.endsWith("MCP_AllPrefab.prefab"), `unexpected prefab path: ${json.path}`);
  }
  {
    const { json } = await ok("flax_spawn_prefab", { prefab: P + "Prefab.prefab", position: { x: 300, y: 150, z: 0 }, name: "MCP_AllPrefabInst" });
    ids.prefabInst = json.id;
  }
  await ok("flax_apply_prefab", { id: ids.prefabInst });
  await ok("flax_break_prefab_link", { id: ids.prefabInst });
  });

  await section("M. import / asset ops", async () => {
  {
    const source = path.resolve(__dirname, "..", "..", "..", "Screenshot.png");
    const { json } = await ok("flax_import_asset", { sourcePath: source, targetFolder: "Content" }, 150000);
    ids.imported = json.imported?.[0]?.id;
    assert(ids.imported, "import produced no asset");
    assert(json.imported.length === 1 && json.imported[0].path.endsWith("Screenshot.flax"), "import reported other files: " + json.imported.map((i) => i.path).join(", "));
    await ok("flax_asset_info", { id: ids.imported });
    await ok("flax_move_asset", { id: ids.imported, newPath: P + "Imported.flax" });
    await ok("flax_asset_info", { path: P + "Imported.flax" });
    await ok("flax_delete_asset", { path: P + "Imported.flax" });
    ids.imported = null;
  }
  await ok("flax_list_assets", { limit: 20 });
  await ok("flax_create_visual_script", { path: P + "VisScript.flax" });
  await ok("flax_delete_asset", { path: P + "VisScript.flax" });
  });

  await section("N. scenes", async () => {
  // The open scene now holds the test actors: it must be refused at once, without a modal dialog.
  await ok("flax_rename_actor", { id: ids.cube, name: "MCP_AllCube" });
  await refused("flax_create_scene", { path: P + "Scene.scene", open: true }, /Unsaved changes in/);
  await refused("flax_open_scene", { path: "Content/Scenes/Main.scene" }, /Unsaved changes in/);
  await ok("flax_create_scene", { path: P + "Scene.scene", open: true, unsaved: "discard" });
  await ok("flax_list_scenes");
  await ok("flax_scene_hierarchy", { depth: 3 });
  await ok("flax_save_scene", { all: true });
  {
    const { json: scenes } = await call("flax_list_scenes");
    const tmp = scenes.find((s) => s.path && s.path.includes("MCP_AllScene"));
    if (tmp) await ok("flax_close_scene", { id: tmp.id });
  }
  await ok("flax_reload_scenes");
  await ok("flax_open_scene", { path: "Content/Scenes/Main.scene" });
  for (let i = 0; i < 20; i++) {
    await sleep(500);
    const { json: s } = await call("flax_list_scenes");
    if (s.some((x) => x.name === "Main")) break;
  }
  });

  await section("O. editor operations", async () => {
  {
    const r = await ok("flax_screenshot", { mode: "viewport" }, 60000);
    assert(r.content.some((c) => c.type === "image"), "screenshot returned no image");
    tmpFiles.push(r.json.path);
  }
  await ok("flax_get_logs", { count: 20 });
  await ok("flax_set_time_scale", { scale: 1 });
  await ok("flax_refresh_assets");
  await ok("flax_play", { mode: "scenes" });
  for (let i = 0; i < 20; i++) {
    await sleep(500);
    const { json } = await call("flax_editor_state");
    if (json.isPlayMode) break;
  }
  await ok("flax_pause", { paused: true });
  await ok("flax_step_frame");
  await ok("flax_pause", { paused: false });
  await ok("flax_stop");
  for (let i = 0; i < 20; i++) {
    await sleep(500);
    const { json } = await call("flax_editor_state");
    if (!json.isPlayMode) break;
  }
  await ok("flax_bake_lightmaps");
  await ok("flax_bake_lightmaps"); // toggle cancel
  await ok("flax_build_navmesh");
  await ok("flax_build_csg");
  await ok("flax_build_game", { platform: "Windows64", configuration: "Development" });
  await ok("flax_build_status");
  await ok("flax_cancel_build", { waitForEnd: true }, 180000);
  });

  await section("P. per-app config exports (Cache only, never real user configs)", async () => {
  for (const app of ["vscode", "cursor", "claude-code", "claude-desktop", "qwen", "qwen-project", "windsurf", "gemini"]) {
    const { json } = await ok("flax_install_config", { app, path: `Cache/mcp-all-${app}.json` });
    const content = JSON.parse(fs.readFileSync(json.path, "utf8"));
    const rootKey = app === "vscode" ? "servers" : "mcpServers";
    assert(content[rootKey]?.flax?.command === "node", `bad config for ${app}`);
    tmpFiles.push(json.path);
  }
  });

  await section("Q. cleanup", async () => {
  for (const key of ["prefabInst", "cube", "rig", "rig2", "sceneAnim", "fx", "terrain", "foliage", "ui", "nav", "audio", "probe"]) {
    if (ids[key]) await maybe("flax_delete_actor", { id: ids[key] });
  }
  for (const p of [P + "MatInst.flax", P + "Mat.flax", P + "Anim.flax", P + "Particles.flax", P + "Prefab.prefab", P + "Scene.scene"]) {
    await maybe("flax_delete_asset", { path: p });
  }
  await ok("flax_execute_csharp", {
    code: `
foreach (var id in new[] { "${ids.looseObject}", "${ids.virtualAsset}" }) {
  var g = Guid.Parse(id);
  var o = FlaxEngine.Object.TryFind<FlaxEngine.Object>(ref g);
  if (o != null) FlaxEngine.Object.Destroy(o);
}
return true;
`,
  });
  // Drop whatever the tests left in the open scene, so that saving everything keeps the project as it was.
  await ok("flax_reload_scenes");
  await sleep(1000);
  await ok("flax_save_all");
  await ok("flax_editor_state");
  });
} finally {
  for (const f of tmpFiles) {
    try { fs.unlinkSync(f); } catch {}
  }
}

// ---- coverage matrix ----
const uncovered = allTools.filter((t) => !results.has(t));
let pass = 0, warn = 0, fail = 0;
for (const [, r] of results) {
  const s = finalStatus(r);
  if (s === "pass") pass++;
  else if (s === "warn") warn++;
  else fail++;
}
console.log(`\nCoverage: ${results.size}/${allTools.length} tools exercised`);
console.log(`pass=${pass} warn=${warn} fail=${fail} uncovered=${uncovered.length}`);
if (aborted.length) console.log("ABORTED SECTIONS: " + aborted.join(" | "));
if (uncovered.length) console.log("UNCOVERED: " + uncovered.join(", "));
const fails = [...results.entries()].filter(([, r]) => finalStatus(r) === "fail");
if (fails.length) console.log("FAILURES:\n" + fails.map(([n, r]) => `  ${n}: ${r.detail}`).join("\n"));
const warns = [...results.entries()].filter(([, r]) => finalStatus(r) === "warn");
if (warns.length) console.log("WARNINGS (engine refusals / preset limits):\n" + warns.map(([n, r]) => `  ${n}: ${r.detail}`).join("\n"));
child.kill();
process.exit(fail || uncovered.length || aborted.length ? 1 : 0);