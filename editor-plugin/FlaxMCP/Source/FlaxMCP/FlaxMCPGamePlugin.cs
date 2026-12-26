using System;
using FlaxEngine;

namespace FlaxMCP
{
    /// <summary>
    /// Game-side plugin for Flax MCP. The MCP bridge itself runs in the editor
    /// (see FlaxMCPEditor.FlaxMCPEditorPlugin); this type links the editor plugin
    /// to a runtime representation so the plugin can be referenced by the game target.
    /// </summary>
    public class FlaxMCPGamePlugin : GamePlugin
    {
        /// <inheritdoc />
        public FlaxMCPGamePlugin()
        {
            _description = new PluginDescription
            {
                Name = "Flax MCP",
                Category = "Tools",
                Author = "Flax MCP",
                Description = "Model Context Protocol bridge for Flax Engine (editor-side HTTP API).",
                Version = new Version(1, 0),
            };
        }

        /// <inheritdoc />
        public override void Initialize()
        {
            base.Initialize();
        }

        /// <inheritdoc />
        public override void Deinitialize()
        {
            base.Deinitialize();
        }
    }
}