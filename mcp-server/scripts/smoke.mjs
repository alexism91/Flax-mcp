#!/usr/bin/env node
/**
 * Smoke test: starts the MCP server over stdio, performs the MCP handshake,
 * lists tools and calls flax_ping. Works with or without the editor running.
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
    } catch {
      // ignore non-JSON lines
    }
  }
});

let stderr = "";
child.stderr.on("data", (c) => (stderr += c.toString()));

function request(method, params, timeoutMs = 15000) {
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

function notify(method, params) {
  child.stdin.write(JSON.stringify({ jsonrpc: "2.0", method, params }) + "\n");
}

function fail(msg) {
  console.error(`FAIL: ${msg}\n--- server stderr ---\n${stderr}`);
  child.kill();
  process.exit(1);
}

try {
  const init = await request("initialize", {
    protocolVersion: "2024-11-05",
    capabilities: {},
    clientInfo: { name: "smoke-test", version: "1.0.0" },
  });
  if (!init.serverInfo?.name) fail("initialize returned no serverInfo");
  console.log(`initialize OK: ${init.serverInfo.name} ${init.serverInfo.version} (protocol ${init.protocolVersion})`);
  notify("notifications/initialized", {});

  const tools = await request("tools/list", {});
  const names = tools.tools.map((t) => t.name);
  if (names.length < 50) fail(`expected >= 50 tools, got ${names.length}`);
  for (const required of ["flax_ping", "flax_spawn_actor", "flax_scene_hierarchy", "flax_screenshot", "flax_compile_scripts", "flax_build_game", "flax_execute_csharp", "flax_call_method", "flax_list_types"]) {
    if (!names.includes(required)) fail(`missing tool ${required}`);
  }
  console.log(`tools/list OK: ${names.length} tools`);

  const ping = await request("tools/call", { name: "flax_ping", arguments: {} }, 30000);
  const text = ping.content?.[0]?.text ?? "";
  if (ping.isError) {
    console.log(`flax_ping returned a clean error (editor not running?): ${text.slice(0, 160)}...`);
  } else {
    console.log(`flax_ping OK: ${text.slice(0, 200)}`);
  }

  console.log("SMOKE TEST PASSED");
  child.kill();
  process.exit(0);
} catch (err) {
  fail(err.message);
}