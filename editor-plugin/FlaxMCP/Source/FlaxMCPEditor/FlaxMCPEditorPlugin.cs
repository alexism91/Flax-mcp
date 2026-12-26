using System;
using FlaxEditor;
using FlaxEditor.GUI;
using FlaxEngine;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Editor plugin that exposes a local HTTP API consumed by the flax-mcp server.
    /// </summary>
    public class FlaxMCPEditorPlugin : EditorPlugin
    {
        private McpBridge _bridge;
        private ToolStripButton _button;
        private CaptureLogHandler _logHandler;
        private ILogHandler _originalLogHandler;

        /// <summary>
        /// The last compilation result (tracked for the MCP compile status command).
        /// </summary>
        public static bool? LastCompilationSuccess;

        /// <inheritdoc />
        public FlaxMCPEditorPlugin()
        {
            _description = new PluginDescription
            {
                Name = "Flax MCP",
                Category = "Tools",
                Author = "Flax MCP",
                Description = "Model Context Protocol bridge for Flax Editor: scenes, actors, assets, scripts, physics and editor control over a local HTTP API.",
                Version = new Version(1, 0),
            };
        }

        /// <inheritdoc />
        public override Type GamePluginType => typeof(FlaxMCP.FlaxMCPGamePlugin);

        /// <inheritdoc />
        public override void InitializeEditor()
        {
            base.InitializeEditor();

            _bridge = new McpBridge();
            _bridge.Start();

            var logger = Debug.Logger;
            if (logger != null)
            {
                _originalLogHandler = logger.LogHandler;
                _logHandler = new CaptureLogHandler(_originalLogHandler);
                logger.LogHandler = _logHandler;
            }

            _button = Editor.UI.ToolStrip.AddButton("MCP", OnToolbarButton);

            McpServer.BridgePort = _bridge.Port;
            McpMenu.Install();

            ScriptsBuilder.CompilationEnd += OnCompilationEnd;
            Level.ScriptsReloaded += OnScriptsReloaded;

            if (_bridge.Port > 0)
                Debug.Log($"[FlaxMCP] HTTP bridge listening on http://127.0.0.1:{_bridge.Port}/ (project: {Globals.ProjectFolder})");
            else
                Debug.LogError("[FlaxMCP] Failed to start the HTTP bridge. See previous errors.");
        }

        /// <inheritdoc />
        public override void DeinitializeEditor()
        {
            Level.ScriptsReloaded -= OnScriptsReloaded;
            ScriptsBuilder.CompilationEnd -= OnCompilationEnd;

            if (_logHandler != null && Debug.Logger != null)
                Debug.Logger.LogHandler = _originalLogHandler;
            _logHandler = null;
            _originalLogHandler = null;

            if (_button != null)
            {
                _button.Dispose();
                _button = null;
            }

            McpMenu.Uninstall();
            McpServer.Stop();

            _bridge?.Stop();
            _bridge = null;

            base.DeinitializeEditor();
        }

        private void OnCompilationEnd(bool success)
        {
            LastCompilationSuccess = success;
        }

        private void OnScriptsReloaded()
        {
            TypeCache.Invalidate();
        }

        private void OnToolbarButton()
        {
            var port = _bridge?.Port ?? 0;
            var status = port > 0 ? $"listening on http://127.0.0.1:{port}/" : "not running";
            MessageBox.Show($"Flax MCP bridge is {status}.\nProject: {Globals.ProjectFolder}", "Flax MCP");
        }
    }
}