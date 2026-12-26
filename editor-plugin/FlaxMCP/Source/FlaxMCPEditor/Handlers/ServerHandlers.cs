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
            var path = JsonHelper.Str(args, "path");
            if (string.IsNullOrEmpty(path)) throw new McpException("Missing 'path' for the configuration file.");
            path = JsonHelper.NormalizePath(path);
            var format = JsonHelper.Str(args, "format", "generic");
            if (string.Equals(format, "generic", System.StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, McpServer.BuildConfig(format).ToString());
            }
            else
            {
                McpServer.InstallConfig(format, path);
            }
            return new { path, format };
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