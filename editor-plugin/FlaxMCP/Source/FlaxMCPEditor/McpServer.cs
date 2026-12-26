using System;
using System.Diagnostics;
using System.IO;
using FlaxEngine;
using Newtonsoft.Json.Linq;
using Debug = FlaxEngine.Debug;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Launches and tracks the flax-mcp Node server process from the editor.
    /// The child's stdin is kept open so the stdio MCP transport stays alive.
    /// </summary>
    public static class McpServer
    {
        private static Process _process;

        /// <summary>Bridge port advertised to the child process.</summary>
        public static int BridgePort { get; set; } = McpBridge.DefaultPort;

        /// <summary>Whether the server process is currently running.</summary>
        public static bool IsRunning => _process != null && !_process.HasExited;

        /// <summary>PID of the running server, or null.</summary>
        public static int? Pid => IsRunning ? _process.Id : (int?)null;

        private static string SettingsPath => StringUtils.CombinePaths(Globals.ProjectCacheFolder, "flax-mcp-server.json");

        /// <summary>Explicit server entry configured by the user (Cache/flax-mcp-server.json).</summary>
        public static string ConfiguredPath
        {
            get
            {
                try
                {
                    if (File.Exists(SettingsPath))
                        return JObject.Parse(File.ReadAllText(SettingsPath))["serverPath"]?.Value<string>();
                }
                catch
                {
                }
                return null;
            }
        }

        /// <summary>Saves the explicit server entry path.</summary>
        public static void SetConfiguredPath(string path)
        {
            Directory.CreateDirectory(Globals.ProjectCacheFolder);
            File.WriteAllText(SettingsPath, new JObject { ["serverPath"] = path }.ToString());
        }

        /// <summary>
        /// Resolves the server entry (dist/index.js): env override, user setting, then folder heuristics.
        /// </summary>
        public static string ResolveServerPath()
        {
            var envFile = Environment.GetEnvironmentVariable("FLAX_MCP_SERVER");
            if (!string.IsNullOrEmpty(envFile) && File.Exists(envFile))
                return Path.GetFullPath(envFile);
            var envRepo = Environment.GetEnvironmentVariable("FLAX_MCP_REPO");
            if (!string.IsNullOrEmpty(envRepo))
            {
                var candidate = Path.Combine(envRepo, "mcp-server", "dist", "index.js");
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            var configured = ConfiguredPath;
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
                return Path.GetFullPath(configured);
            var dir = new DirectoryInfo(Globals.ProjectFolder);
            for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
            {
                foreach (var candidate in new[]
                {
                    Path.Combine(dir.FullName, "flax-mcp", "mcp-server", "dist", "index.js"),
                    Path.Combine(dir.FullName, "mcp-server", "dist", "index.js"),
                })
                {
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        /// <summary>Starts the server process. Returns its PID.</summary>
        public static int Start()
        {
            if (IsRunning)
                throw new McpException($"MCP server already running (PID {_process.Id}).");
            var serverPath = ResolveServerPath();
            if (serverPath == null)
                throw new McpException("MCP server entry not found. Build it (cd mcp-server && npm install && npm run build) or set its path via MCP > Choisir le chemin du serveur… (or FLAX_MCP_SERVER).");
            var node = Environment.GetEnvironmentVariable("FLAX_MCP_NODE");
            if (string.IsNullOrEmpty(node)) node = "node";
            var psi = new ProcessStartInfo(node, "\"" + serverPath + "\"")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(serverPath),
            };
            psi.EnvironmentVariables["FLAX_PROJECT"] = Globals.ProjectFolder;
            psi.EnvironmentVariables["FLAX_MCP_PORT"] = BridgePort.ToString();
            var token = Environment.GetEnvironmentVariable("FLAX_MCP_TOKEN");
            if (!string.IsNullOrEmpty(token))
                psi.EnvironmentVariables["FLAX_MCP_TOKEN"] = token;
            try
            {
                _process = Process.Start(psi);
            }
            catch (Exception ex)
            {
                throw new McpException($"Failed to start '{node}': {ex.Message}. Is Node.js installed and on PATH?");
            }
            _process.OutputDataReceived += (_, e) => { if (e.Data != null) Debug.Log("[MCP server] " + e.Data); };
            _process.ErrorDataReceived += (_, e) => { if (e.Data != null) Debug.Log("[MCP server] " + e.Data); };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            _process.EnableRaisingEvents = true;
            _process.Exited += (_, _) => Debug.Log($"[MCP server] process exited (code {_process?.ExitCode}).");
            // Keep stdin open: closing it would end the stdio MCP transport.
            Debug.Log($"[FlaxMCP] MCP server started (PID {_process.Id}): {serverPath}");
            return _process.Id;
        }

        /// <summary>Stops the server process if running.</summary>
        public static void Stop()
        {
            if (_process == null) return;
            try
            {
                if (!_process.HasExited)
                    _process.Kill(true);
            }
            catch
            {
            }
            _process = null;
            Debug.Log("[FlaxMCP] MCP server stopped.");
        }

        /// <summary>Builds the MCP client configuration JSON for the given format.</summary>
        public static JObject BuildConfig(string format)
        {
            var serverPath = ResolveServerPath() ?? "<chemin/vers/flax-mcp/mcp-server/dist/index.js>";
            var entry = new JObject
            {
                ["command"] = Environment.GetEnvironmentVariable("FLAX_MCP_NODE") ?? "node",
                ["args"] = new JArray(serverPath),
                ["env"] = new JObject
                {
                    ["FLAX_PROJECT"] = Globals.ProjectFolder,
                    ["FLAX_MCP_PORT"] = BridgePort.ToString(),
                },
            };
            var rootKey = string.Equals(format, "vscode", StringComparison.OrdinalIgnoreCase) ? "servers" : "mcpServers";
            return new JObject { [rootKey] = new JObject { ["flax"] = entry } };
        }

        /// <summary>Writes (merging into an existing file) the client configuration.</summary>
        public static string InstallConfig(string format, string path)
        {
            var rootKey = string.Equals(format, "vscode", StringComparison.OrdinalIgnoreCase) ? "servers" : "mcpServers";
            JObject root = null;
            if (File.Exists(path))
            {
                try { root = JObject.Parse(File.ReadAllText(path)); }
                catch { throw new McpException($"Existing file is not valid JSON: {path}"); }
            }
            root ??= new JObject();
            if (!(root[rootKey] is JObject servers))
            {
                servers = new JObject();
                root[rootKey] = servers;
            }
            servers["flax"] = BuildConfig(format)[rootKey]["flax"];
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, root.ToString());
            return path;
        }
    }
}