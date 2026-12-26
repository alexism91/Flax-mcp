using System;
using System.IO;
using FlaxEditor;
using FlaxEditor.GUI;
using FlaxEngine;
using Newtonsoft.Json.Linq;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Top-level "MCP" menu in the editor main menu bar: server lifecycle and mcp.json configuration UI.
    /// </summary>
    public static class McpMenu
    {
        private static MainMenuButton _button;

        /// <summary>Installs the menu.</summary>
        public static void Install()
        {
            var mainMenu = Editor.Instance.UI.MainMenu;
            _button = mainMenu.GetOrAddButton("MCP");
            var menu = _button.ContextMenu;
            menu.AddButton("Démarrer le serveur MCP", () => Guard(() =>
            {
                var pid = McpServer.Start();
                MessageBox.Show($"Serveur MCP démarré (PID {pid}).\nEntrée : {McpServer.ResolveServerPath()}", "Flax MCP");
            }));
            menu.AddButton("Arrêter le serveur MCP", () => Guard(() =>
            {
                McpServer.Stop();
                MessageBox.Show("Serveur MCP arrêté.", "Flax MCP");
            }));
            menu.AddButton("Statut du serveur MCP", () => MessageBox.Show(StatusText(), "Flax MCP"));
            menu.AddSeparator();
            menu.AddButton("Enregistrer mcp.json…", () => Guard(SaveConfigDialog));
            menu.AddButton("Installer pour VS Code (.vscode/mcp.json)", () => Guard(() =>
            {
                var path = McpServer.InstallConfig("vscode", StringUtils.CombinePaths(Globals.ProjectFolder, ".vscode", "mcp.json"));
                MessageBox.Show($"Configuration VS Code installée :\n{path}", "Flax MCP");
            }));
            menu.AddButton("Installer pour Cursor (.cursor/mcp.json)", () => Guard(() =>
            {
                var path = McpServer.InstallConfig("cursor", StringUtils.CombinePaths(Globals.ProjectFolder, ".cursor", "mcp.json"));
                MessageBox.Show($"Configuration Cursor installée :\n{path}", "Flax MCP");
            }));
            menu.AddButton("Copier la configuration MCP", () => Guard(() =>
            {
                Clipboard.Text = McpServer.BuildConfig("generic").ToString();
                MessageBox.Show("Configuration MCP copiée dans le presse-papiers.", "Flax MCP");
            }));
            menu.AddSeparator();
            menu.AddButton("Choisir le chemin du serveur…", () => Guard(PickServerPath));
            menu.AddButton("Ouvrir le dossier du serveur", () => Guard(() =>
            {
                var path = McpServer.ResolveServerPath();
                if (path == null) throw new McpException("Chemin du serveur introuvable (voir MCP > Choisir le chemin du serveur…).");
                FileSystem.ShowFileExplorer(Path.GetDirectoryName(path));
            }));
        }

        /// <summary>Removes the menu.</summary>
        public static void Uninstall()
        {
            if (_button != null)
            {
                _button.Dispose();
                _button = null;
            }
        }

        /// <summary>Human-readable status for the menu and the bridge command.</summary>
        public static string StatusText()
        {
            var path = McpServer.ResolveServerPath();
            return $"Pont HTTP : http://127.0.0.1:{McpServer.BridgePort}/\n" +
                   $"Serveur MCP : {(McpServer.IsRunning ? $"en cours (PID {McpServer.Pid})" : "arrêté")}\n" +
                   $"Entrée serveur : {path ?? "introuvable"}\n" +
                   $"Projet : {Globals.ProjectFolder}";
        }

        private static void SaveConfigDialog()
        {
            var failed = FileSystem.ShowSaveFileDialog(
                Editor.Instance.Windows.MainWindow,
                Globals.ProjectFolder,
                "Configuration MCP\0*.json\0Tous les fichiers\0*.*",
                false,
                "Enregistrer la configuration MCP (mcp.json)",
                out var paths);
            if (failed || paths == null || paths.Length == 0)
                return;
            var path = paths[0];
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                path += ".json";
            File.WriteAllText(path, McpServer.BuildConfig("generic").ToString());
            MessageBox.Show($"Configuration enregistrée :\n{path}", "Flax MCP");
        }

        private static void PickServerPath()
        {
            var initial = McpServer.ResolveServerPath();
            var failed = FileSystem.ShowOpenFileDialog(
                Editor.Instance.Windows.MainWindow,
                initial != null ? Path.GetDirectoryName(initial) : Globals.ProjectFolder,
                "Entrée du serveur MCP\0index.js\0Tous les fichiers\0*.*",
                false,
                "Choisir l'entrée du serveur MCP (mcp-server/dist/index.js)",
                out var paths);
            if (failed || paths == null || paths.Length == 0)
                return;
            McpServer.SetConfiguredPath(paths[0]);
            MessageBox.Show($"Chemin du serveur enregistré :\n{paths[0]}", "Flax MCP");
        }

        private static void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Debug.LogError("[FlaxMCP] " + ex.Message);
                MessageBox.Show(ex.Message, "Flax MCP");
            }
        }
    }
}