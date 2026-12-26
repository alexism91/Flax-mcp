using System.IO;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Bridge commands backing the MCP menu (server lifecycle + mcp.json export), also usable headlessly.
    /// </summary>
    public static class ServerHandlers
    {
        /// <summary>Registers commands.</summary>
        public static void Register(McpBridge bridge)
        {
            bridge.Register("mcp.server_start", ServerStart);
            bridge.Register("mcp.server_stop", ServerStop);
            bridge.Register("mcp.server_status", ServerStatus);
            bridge.Register("mcp.export_config", ExportConfig);
            bridge.Register("mcp.config_targets", ConfigTargets);
            bridge.Register("mcp.set_server_path", SetServerPath);
        }

        private static object ServerStart(JObject args)
        {
            var pid = McpServer.Start();
            return new { pid, serverPath = McpServer.ResolveServerPath() };
        }

        private static object ServerStop(JObject args)
        {
            var wasRunning = McpServer.IsRunning;
            McpServer.Stop();
            return new { stopped = wasRunning };
        }

        private static object ServerStatus(JObject args)
        {
            return new JObject
            {
                ["running"] = McpServer.IsRunning,
                ["pid"] = McpServer.Pid,
                ["serverPath"] = McpServer.ResolveServerPath(),
                ["configuredPath"] = McpServer.ConfiguredPath,
                ["bridgePort"] = McpServer.BridgePort,
                ["project"] = Globals.ProjectFolder,
            };
        }

        private static object ExportConfig(JObject args)
        {
            var app = JsonHelper.Str(args, "app") ?? JsonHelper.Str(args, "format", "generic");
            if (string.Equals(app, "generic", System.StringComparison.OrdinalIgnoreCase))
            {
                var path = JsonHelper.Str(args, "path");
                if (string.IsNullOrEmpty(path)) throw new McpException("Missing 'path' for the configuration file.");
                path = JsonHelper.NormalizePath(path);
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, McpServer.BuildConfig("mcpServers").ToString());
                return new { path, app = "generic", rootKey = "mcpServers" };
            }
            if (!McpServer.TryGetTarget(app, out var target))
            {
                var names = new System.Collections.Generic.List<string>();
                foreach (var t in McpServer.AppTargets) names.Add(t.App);
                throw new McpException($"Unknown app '{app}'. Supported: {string.Join(", ", names)} (or 'generic' with an explicit path).");
            }
            var explicitPath = JsonHelper.Str(args, "path");
            var dest = string.IsNullOrEmpty(explicitPath) ? target.Path : JsonHelper.NormalizePath(explicitPath);
            McpServer.InstallConfig(target.RootKey, dest);
            return new { path = dest, app = target.App, rootKey = target.RootKey };
        }

        private static object ConfigTargets(JObject args)
        {
            var arr = new JArray();
            foreach (var t in McpServer.AppTargets)
            {
                arr.Add(new JObject
                {
                    ["app"] = t.App,
                    ["label"] = t.Label,
                    ["path"] = t.Path,
                    ["rootKey"] = t.RootKey,
                });
            }
            return arr;
        }

        private static object SetServerPath(JObject args)
        {
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new McpException("Missing or nonexistent 'path' (mcp-server/dist/index.js).");
            McpServer.SetConfiguredPath(Path.GetFullPath(path));
            return new { serverPath = McpServer.ResolveServerPath() };
        }
    }
}