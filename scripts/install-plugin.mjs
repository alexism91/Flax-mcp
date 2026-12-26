#!/usr/bin/env node
/**
 * Installs the FlaxMCP editor plugin into a Flax project.
 *
 * Usage:
 *   node install-plugin.mjs --project "C:/path/MyProject" [--engine "C:/path/Flax Engine"] [--build] [--force] [--configuration Development]
 *
 * Steps:
 *   1. Copies editor-plugin/FlaxMCP into <project>/Plugins/FlaxMCP
 *   2. Adds the plugin reference to the project's .flaxproj
 *   3. Optionally builds the editor target with Flax.Build (--build)
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..');
const pluginSource = path.join(repoRoot, 'editor-plugin', 'FlaxMCP');

function parseArgs(argv) {
  const args = { configuration: 'Development' };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--project') args.project = argv[++i];
    else if (a === '--engine') args.engine = argv[++i];
    else if (a === '--configuration') args.configuration = argv[++i];
    else if (a === '--build') args.build = true;
    else if (a === '--force') args.force = true;
    else if (a === '--print-config') args.printConfig = true;
    else if (a === '--help' || a === '-h') args.help = true;
    else throw new Error(`Unknown argument: ${a}`);
  }
  return args;
}

function findProjectFile(projectDir) {
  const entries = fs.readdirSync(projectDir).filter((f) => f.endsWith('.flaxproj'));
  if (entries.length === 0) throw new Error(`No .flaxproj found in ${projectDir}`);
  // Prefer the file matching the folder name, otherwise the first one.
  const base = path.basename(projectDir);
  const match = entries.find((f) => path.basename(f, '.flaxproj').replace(/\s+/g, '') === base.replace(/\s+/g, ''));
  return path.join(projectDir, match ?? entries[0]);
}

function copyPlugin(projectDir, force) {
  const dest = path.join(projectDir, 'Plugins', 'FlaxMCP');
  if (fs.existsSync(dest)) {
    if (!force) {
      console.log(`Plugin already present: ${dest} (use --force to overwrite)`);
      return dest;
    }
    fs.rmSync(dest, { recursive: true, force: true });
  }
  fs.cpSync(pluginSource, dest, {
    recursive: true,
    filter: (src) => {
      const rel = path.relative(pluginSource, src);
      return !rel.split(path.sep).some((p) => p === 'Binaries' || p === 'Cache' || p === 'Output');
    },
  });
  console.log(`Plugin copied to ${dest}`);
  return dest;
}

function patchProjectFile(projectFile) {
  const raw = fs.readFileSync(projectFile, 'utf8');
  let proj;
  try {
    proj = JSON.parse(raw);
  } catch (err) {
    throw new Error(`Cannot parse ${projectFile} as JSON (${err.message}). Add the reference manually:\n  { "Name": "$(ProjectPath)/Plugins/FlaxMCP/FlaxMCP.flaxproj" }`);
  }
  proj.References ??= [];
  const refName = '$(ProjectPath)/Plugins/FlaxMCP/FlaxMCP.flaxproj';
  const exists = proj.References.some((r) => (r.Name ?? '').replace(/\\/g, '/').includes('Plugins/FlaxMCP/FlaxMCP.flaxproj'));
  if (!exists) {
    proj.References.push({ Name: refName });
    fs.writeFileSync(projectFile, JSON.stringify(proj, null, '\t') + '\n');
    console.log(`Reference added to ${projectFile}`);
  } else {
    console.log(`Reference already present in ${projectFile}`);
  }
  return proj;
}

function detectEngine(projectDir, explicit) {
  if (explicit) return explicit;
  if (process.env.FLAX_ENGINE) return process.env.FLAX_ENGINE;
  // Look at generated csproj HintPaths.
  const sourceDir = path.join(projectDir, 'Source');
  if (fs.existsSync(sourceDir)) {
    for (const f of fs.readdirSync(sourceDir).filter((f) => f.endsWith('.csproj'))) {
      const text = fs.readFileSync(path.join(sourceDir, f), 'utf8');
      const m = text.match(/<HintPath>([^<]*FlaxEngine\.CSharp\.dll)<\/HintPath>/);
      if (m) {
        // <engine>/Binaries/Editor/Win64/<Config>/FlaxEngine.CSharp.dll
        const dllDir = path.dirname(m[1]);
        const engine = path.resolve(dllDir, '..', '..', '..', '..');
        if (fs.existsSync(path.join(engine, 'Flax.flaxproj'))) return engine;
      }
    }
  }
  return null;
}

function build(projectDir, proj, engine, configuration) {
  if (!engine) throw new Error('Engine path not found. Pass --engine "<path to Flax Engine>" or set FLAX_ENGINE.');
  const buildTool = path.join(engine, 'Binaries', 'Tools', 'Flax.Build.exe');
  if (!fs.existsSync(buildTool)) throw new Error(`Flax.Build not found: ${buildTool}`);
  const editorTarget = proj.EditorTarget ?? 'GameEditorTarget';
  const args = [
    '-log',
    `-workspace=${projectDir}`,
    '-arch=x64',
    `-configuration=${configuration}`,
    '-platform=Windows',
    `-buildTargets=${editorTarget}`,
    '-skiptargets=FlaxGame,FlaxEditor',
    '-build',
  ];
  console.log(`\nBuilding ${editorTarget} (${configuration})...\n  "${buildTool}" ${args.join(' ')}\n`);
  const result = spawnSync(buildTool, args, { stdio: 'inherit', cwd: projectDir });
  if (result.status !== 0) throw new Error(`Flax.Build failed with exit code ${result.status}`);
  console.log('\nBuild succeeded.');
}

function printConfig(serverEntry) {
  const config = {
    mcpServers: {
      flax: {
        command: 'node',
        args: [serverEntry],
        env: { FLAX_MCP_PORT: '8765' },
      },
    },
  };
  console.log('\nMCP client configuration (Claude Desktop / Qwen / Cursor / VS Code):');
  console.log(JSON.stringify(config, null, 2));
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help || (!args.project && !args.printConfig)) {
    console.log('Usage: node install-plugin.mjs --project <path> [--engine <path>] [--build] [--force] [--configuration Development] [--print-config]');
    process.exit(args.help ? 0 : 1);
  }
  const serverEntry = path.join(repoRoot, 'mcp-server', 'dist', 'index.js');
  if (args.printConfig) printConfig(serverEntry);
  if (!args.project) return;

  const projectDir = path.resolve(args.project);
  if (!fs.existsSync(projectDir)) throw new Error(`Project directory not found: ${projectDir}`);
  const projectFile = findProjectFile(projectDir);
  console.log(`Project: ${projectFile}`);
  copyPlugin(projectDir, args.force);
  const proj = patchProjectFile(projectFile);
  if (args.build) {
    const engine = detectEngine(projectDir, args.engine);
    build(projectDir, proj, engine, args.configuration);
  }
  console.log('\nDone. Next steps:');
  console.log('  1. Open the project in Flax Editor (the plugin compiles/loads automatically).');
  console.log('  2. Build the MCP server: cd mcp-server && npm install && npm run build');
  console.log('  3. Register the server in your MCP client (see --print-config).');
}

try {
  main();
} catch (err) {
  console.error(`Error: ${err.message}`);
  process.exit(1);
}