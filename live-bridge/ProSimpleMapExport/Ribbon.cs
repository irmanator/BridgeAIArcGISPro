// Added in this fork of Jasper0122/CLI-Anything-Arcgis-Pro (Apache-2.0). See CHANGES.md.
using System;
using System.IO;
using System.Text.Json;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;

namespace ProSimpleMapExport
{
    /// <summary>Port and on/off state, shared with mcp_server.py through arcgis-bridge.json.</summary>
    internal static class BridgeSettings
    {
        public const int DefaultPort = 5005;
        private static string FilePath => Path.Combine(BridgeServer.BaseDir, "arcgis-bridge.json");
        public static int Port { get; private set; } = DefaultPort;
        public static bool Enabled { get; private set; } = true;

        public static bool ValidPort(int p) => p >= 1024 && p <= 65535;

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
                if (doc.RootElement.TryGetProperty("port", out var p) && p.TryGetInt32(out var n) && ValidPort(n)) Port = n;
                if (doc.RootElement.TryGetProperty("enabled", out var e)) Enabled = e.ValueKind != JsonValueKind.False;
            }
            catch (Exception ex) { BridgeServer.Log("settings ignored: " + ex.Message); }
        }

        public static void Save(int port, bool enabled)
        {
            Directory.CreateDirectory(BridgeServer.BaseDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new { port, enabled }));
            Port = port; Enabled = enabled;
        }
    }

    /// <summary>Toggle: highlighted while the bridge accepts connections. The choice is remembered.</summary>
    internal class ConnectButton : Button
    {
        protected override void OnClick()
        {
            try
            {
                if (BridgeServer.IsRunning) { BridgeServer.Stop(); BridgeSettings.Save(BridgeSettings.Port, false); }
                else { BridgeServer.Start(); BridgeSettings.Save(BridgeSettings.Port, true); }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not start on port {BridgeSettings.Port}: {ex.Message}\n\n" +
                    "Another program, or a second ArcGIS Pro window, may be using this port. Try a different one.", "AI Bridge");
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

    /// <summary>Port number; applied with Enter.</summary>
    internal class PortEditBox : EditBox
    {
        public PortEditBox() { Text = BridgeSettings.Port.ToString(); }

        protected override void OnEnter()
        {
            int old = BridgeSettings.Port;
            if (!int.TryParse(Text?.Trim(), out var port) || !BridgeSettings.ValidPort(port))
            {
                MessageBox.Show("The port must be a number from 1024 to 65535.", "AI Bridge");
                Text = old.ToString(); return;
            }
            if (port == old) return;
            bool wasRunning = BridgeServer.IsRunning;
            try
            {
                BridgeServer.Stop();
                BridgeSettings.Save(port, BridgeSettings.Enabled);
                if (wasRunning) BridgeServer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Port {port} cannot be used: {ex.Message}", "AI Bridge");
                try { BridgeSettings.Save(old, BridgeSettings.Enabled); if (wasRunning) BridgeServer.Start(); }
                catch (Exception ex2) { BridgeServer.Log("could not go back to the old port: " + ex2.Message); }
                Text = old.ToString();
            }
        }
    }
}
