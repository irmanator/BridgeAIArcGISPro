// Added in this fork of Jasper0122/CLI-Anything-Arcgis-Pro (Apache-2.0). See CHANGES.md.
using System;
using System.IO;
using System.Text.Json;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;

namespace ProSimpleMapExport
{
    /// <summary>The port, shared with mcp_server.py through arcgis-bridge.json.</summary>
    internal static class BridgeSettings
    {
        public const int DefaultPort = 4004;
        private static string FilePath => Path.Combine(BridgeServer.BaseDir, "arcgis-bridge.json");
        public static int Port { get; set; } = DefaultPort;

        public static bool TryParsePort(string text, out int port) =>
            int.TryParse(text?.Trim(), out port) && port >= 1024 && port <= 65535;

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
                if (doc.RootElement.TryGetProperty("port", out var p) && TryParsePort(p.ToString(), out var n)) Port = n;
            }
            catch (Exception ex) { BridgeServer.Log("settings ignored: " + ex.Message); }
        }

        /// <summary>Called once the bridge listens, so the MCP server always finds a working port.</summary>
        public static void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(new { port = Port }));
    }

    /// <summary>Connects on the port in the box, or disconnects. The bridge always connects when Pro starts.</summary>
    internal class ConnectButton : Button
    {
        protected override void OnClick()
        {
            if (BridgeServer.IsRunning) BridgeServer.Stop();
            else if (!BridgeSettings.TryParsePort(PortEditBox.Typed ?? BridgeSettings.Port.ToString(), out var port))
                MessageBox.Show("The port must be a number from 1024 to 65535.", "AI Bridge");
            else
            {
                BridgeSettings.Port = port;
                try { BridgeServer.Start(); }
                catch (Exception ex)
                {
                    MessageBox.Show($"Could not connect on port {port}: {ex.Message}\n\n" +
                        "Another program, or a second ArcGIS Pro window, may be using this port. Try a different one.", "AI Bridge");
                }
            }
            OnUpdate();
        }

        protected override void OnUpdate()
        {
            bool on = BridgeServer.IsRunning;
            IsChecked = on;
            Caption = on ? "Connected" : "Connect";
        }
    }

    /// <summary>Port number. Locked while connected; used by the next click on Connect.</summary>
    internal class PortEditBox : EditBox
    {
        /// <summary>What the box shows now, also when Enter was not pressed. Null until the box exists.</summary>
        internal static string Typed { get; private set; }

        public PortEditBox() { Text = Typed = BridgeSettings.Port.ToString(); Enabled = !BridgeServer.IsRunning; }

        protected override void OnTextChange(string text) => Typed = text;

        protected override void OnUpdate()
        {
            bool on = BridgeServer.IsRunning;
            Enabled = !on;
            if (on && Text != BridgeSettings.Port.ToString()) Text = Typed = BridgeSettings.Port.ToString();
        }
    }
}
