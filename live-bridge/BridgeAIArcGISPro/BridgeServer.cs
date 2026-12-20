// Modified from Jasper0122/CLI-Anything-Arcgis-Pro (Apache-2.0). See CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Core.Geoprocessing;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;

namespace BridgeAIArcGISPro
{
    /// <summary>
    /// In-process bridge: a tiny loopback HTTP server that lets an EXTERNAL process
    /// (Claude / an MCP server) send structured commands to the LIVE ArcGIS Pro session.
    ///
    /// Why this works where external ArcPy can't: this code runs inside Pro, so it can
    /// reach Project.Current / the open maps & layouts and execute on the MCT via
    /// QueuedTask.Run. The user watches the result in the Pro window; the caller gets JSON.
    ///
    /// Uses a raw TcpListener on 127.0.0.1 (no admin / no URL-ACL needed) speaking
    /// minimal HTTP/1.1. Protocol: POST a JSON body {"command": "...", ...params}.
    /// </summary>
    internal static partial class BridgeServer
    {
        public static int Port => BridgeSettings.Port;
        public const string Version = "0.4.1";
        // BRIDGE_AI_HOME gives a second Pro (e.g. for tests) its own port, token and log.
        internal static readonly string BaseDir = Environment.GetEnvironmentVariable("BRIDGE_AI_HOME") is string home && Path.IsPathFullyQualified(home)
            ? Path.GetFullPath(home) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cli-anything");
        public static readonly string LogPath = Path.Combine(BaseDir, "arcgis-bridge.log");
        private static readonly string TokenPath = Path.Combine(BaseDir, "arcgis-bridge.token");
        private static string _token;
        private static TcpListener _listener;
        private static Thread _thread;
        private static volatile bool _running;

        public static void Log(string msg)
        {
            try { File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}\r\n"); } catch { }
        }

        public static void Start()
        {
            Log("BridgeServer.Start() called");
            if (_running) { Log("  already running"); return; }
            try
            {
                Directory.CreateDirectory(BaseDir);
                _token = File.Exists(TokenPath) ? File.ReadAllText(TokenPath).Trim() : null;
                if (string.IsNullOrEmpty(_token) || _token.Length < 32)
                {
                    // First run: create a random per-user secret shared with mcp_server.py.
                    _token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                    File.WriteAllText(TokenPath, _token);
                    Log("  token created");
                }
                var listener = new TcpListener(IPAddress.Loopback, Port) { ExclusiveAddressUse = true };
                listener.Start();
                _listener = listener;
                _running = true;
                _thread = new Thread(() => Loop(listener)) { IsBackground = true, Name = "ArcGISProBridge" };
                _thread.Start();
                BridgeSettings.Save();
                Log($"  listening on 127.0.0.1:{Port}");
            }
            catch (Exception ex)
            {
                Log("  Start FAILED: " + ex);
                throw;
            }
        }

        public static bool IsRunning => _running;

        public static void Stop()
        {
            _running = false;
            try { _listener?.Stop(); } catch { /* ignore */ }
            Log("stopped");
        }

        private static void Loop(TcpListener listener)
        {
            while (_running && _listener == listener)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch { Thread.Sleep(50); continue; }   // stopped, or a transient accept error
                // One thread per request, so a long tool does not block status calls.
                System.Threading.Tasks.Task.Factory.StartNew(() =>
                {
                    try { Handle(client); }
                    catch { /* one bad request must not matter to the others */ }
                    finally { try { client.Close(); } catch { } }
                }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
            }
        }

        private static void Handle(TcpClient client)
        {
            // A stalled or oversized request must not hold a thread forever.
            client.ReceiveTimeout = 10000; client.SendTimeout = 10000;
            var stream = client.GetStream();

            // --- read headers until CRLF CRLF ---
            var header = new StringBuilder();
            while (true)
            {
                int b = stream.ReadByte();
                if (b < 0) break;
                header.Append((char)b);
                if (header.Length > 16384) return;
                if (header.Length >= 4 && header.ToString(header.Length - 4, 4) == "\r\n\r\n") break;
            }

            int contentLength = 0;
            string tokenHdr = null, hostHdr = null; bool hasOrigin = false;
            foreach (var line in header.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(line.Substring("Content-Length:".Length).Trim(), out contentLength);
                else if (line.StartsWith("X-Bridge-Token:", StringComparison.OrdinalIgnoreCase))
                    tokenHdr = line.Substring("X-Bridge-Token:".Length).Trim();
                else if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                    hostHdr = line.Substring("Host:".Length).Trim().ToLowerInvariant();
                else if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))
                    hasOrigin = true;
            }
            // Security: browsers always send Origin on cross-site POSTs -> reject; check Host
            // (DNS rebinding) and a shared secret that only local files can read.
            bool hostOk = hostHdr == "127.0.0.1:" + Port || hostHdr == "localhost:" + Port;
            if (hasOrigin || !hostOk || !FixedTimeEquals(tokenHdr, _token))
            {
                Log("  request rejected (origin/host/token)");
                var deny = Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                stream.Write(deny, 0, deny.Length); stream.Flush();
                return;
            }

            string body = "";
            if (contentLength > 32 * 1024 * 1024) return;
            if (contentLength > 0)
            {
                var buf = new byte[contentLength];
                int read = 0;
                while (read < contentLength)
                {
                    int r = stream.Read(buf, read, contentLength - read);
                    if (r <= 0) break;
                    read += r;
                }
                body = Encoding.UTF8.GetString(buf, 0, read);
            }

            string json = Dispatch(body);
            var payload = Encoding.UTF8.GetBytes(json);
            var head = "HTTP/1.1 200 OK\r\n" +
                       "Content-Type: application/json; charset=utf-8\r\n" +
                                              $"Content-Length: {payload.Length}\r\n" +
                       "Connection: close\r\n\r\n";
            var headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string Dispatch(string body)
        {
            try
            {
                string command = "ping";
                JsonElement root = default;
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    root = doc.RootElement.Clone();
                    if (root.TryGetProperty("command", out var c)) command = c.GetString();
                }

                object data;
                var re = root; // capture for use inside the MCT lambdas
                // Pro's worker thread is taken while a tool runs. Answer now instead of queueing an
                // edit that would be applied long after the caller gave up.
                if (command != "gp_status" && BusyJob(TimeSpan.FromSeconds(command == "ping" ? 2 : 10)) is GpJob busy)
                {
                    if (command == "ping")
                        return Json(true, new { bridge = "BridgeAIArcGISPro", version = Version, port = Port, project = (string)null, busy = true, job_id = busy.Id, tool = busy.Tool, progress = busy.Progress }, null);
                    return Json(false, null, $"ArcGIS Pro is busy with geoprocessing job {busy.Id} ({busy.Tool}); nothing was changed. Follow it with gp_status, then try again.");
                }
                switch (command)
                {
                    case "ping":
                        data = QueuedTask.Run(() => (object)DoPing()).GetAwaiter().GetResult();
                        break;
                    case "export_layout":
                        data = QueuedTask.Run(() => (object)DoExport(re)).GetAwaiter().GetResult();
                        break;
                    case "zoom_to":
                        data = DoZoomTo(re).GetAwaiter().GetResult();
                        break;
                    case "query":
                        data = QueuedTask.Run(() => (object)DoQuery(re)).GetAwaiter().GetResult();
                        break;
                    case "list_layers":
                        data = QueuedTask.Run(() => (object)DoListLayers(re)).GetAwaiter().GetResult();
                        break;
                    case "set_layer_color":
                        data = QueuedTask.Run(() => RunEdit(re, DoSetLayerColor)).GetAwaiter().GetResult();
                        break;
                    case "list_layouts": data = QueuedTask.Run(() => (object)DoListLayouts(re)).GetAwaiter().GetResult(); break;
                    case "list_elements": data = QueuedTask.Run(() => (object)DoListElements(re)).GetAwaiter().GetResult(); break;
                    case "move_element": data = QueuedTask.Run(() => RunEdit(re, DoMoveElement)).GetAwaiter().GetResult(); break;
                    case "resize_element": data = QueuedTask.Run(() => RunEdit(re, DoResizeElement)).GetAwaiter().GetResult(); break;
                    case "set_text_style": data = QueuedTask.Run(() => RunEdit(re, DoSetTextStyle)).GetAwaiter().GetResult(); break;
                    case "set_layer_labels": data = QueuedTask.Run(() => RunEdit(re, DoSetLayerLabels)).GetAwaiter().GetResult(); break;
                    case "get_definition": data = QueuedTask.Run(() => (object)DoGetDefinition(re)).GetAwaiter().GetResult(); break;
                    case "set_definition": data = QueuedTask.Run(() => RunEdit(re, DoSetDefinition)).GetAwaiter().GetResult(); break;
                    case "add_element": data = QueuedTask.Run(() => RunEdit(re, DoAddElement)).GetAwaiter().GetResult(); break;
                    case "delete_elements": data = QueuedTask.Run(() => RunEdit(re, DoDeleteElements)).GetAwaiter().GetResult(); break;
                    case "set_element": data = QueuedTask.Run(() => RunEdit(re, DoSetElement)).GetAwaiter().GetResult(); break;
                    case "arrange_elements": data = QueuedTask.Run(() => RunEdit(re, DoArrangeElements)).GetAwaiter().GetResult(); break;
                    case "set_grid": data = QueuedTask.Run(() => RunEdit(re, DoSetGrid)).GetAwaiter().GetResult(); break;
                    case "set_renderer": data = QueuedTask.Run(() => RunEdit(re, DoSetRenderer)).GetAwaiter().GetResult(); break;
                    case "set_layer_properties": data = QueuedTask.Run(() => RunEdit(re, DoSetLayerProperties)).GetAwaiter().GetResult(); break;
                    case "layout_style": data = QueuedTask.Run(() => RunEdit(re, DoLayoutStyle)).GetAwaiter().GetResult(); break;
                    case "undo_last": data = QueuedTask.Run(() => (object)DoUndoLast(re)).GetAwaiter().GetResult(); break;
                    case "save_project": data = DoSaveProject(); break;
                    case "open_layout": data = DoOpenLayout(re).GetAwaiter().GetResult(); break;
                    case "run_gp":
                        // ExecuteToolAsync manages its own threading; do NOT wrap in QueuedTask.
                        data = DoStartGp(re);
                        break;
                    case "gp_status": data = DoGpStatus(re); break;
                    case "open_map": data = DoOpenMap(re).GetAwaiter().GetResult(); break;
                    default:
                        return Json(false, null, $"unknown command: {command}");
                }
                return Json(true, data, null);
            }
            catch (Exception ex)
            {
                Log("Dispatch error: " + ex);
                return Json(false, null, ex.Message);
            }
        }

        // ---- command handlers (all run on the MCT) ----

        private static object DoPing()
        {
            var proj = Project.Current;
            return new
            {
                bridge = "BridgeAIArcGISPro",
                version = Version,
                port = Port,
                project = proj?.Name,
                projectPath = proj?.URI,
                maps = proj?.GetItems<MapProjectItem>().Select(m => m.Name).ToArray() ?? Array.Empty<string>(),
                layouts = proj?.GetItems<LayoutProjectItem>().Select(l => l.Name).ToArray() ?? Array.Empty<string>(),
                activeLayout = LayoutView.Active?.Layout?.Name,
                activeMap = MapView.Active?.Map?.Name
            };
        }

        private static object DoExport(JsonElement root)
        {
            string layoutName = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("layout", out var l) ? l.GetString() : null;
            string outPath = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("out", out var o) ? o.GetString() : null;
            int dpi = 300;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("dpi", out var d) && d.TryGetInt32(out var dv)) dpi = dv;

            if (string.IsNullOrWhiteSpace(outPath))
                throw new Exception("missing 'out' (output PDF path)");

            Layout layout = null;
            if (!string.IsNullOrWhiteSpace(layoutName))
            {
                var item = Project.Current.GetItems<LayoutProjectItem>()
                    .FirstOrDefault(i => string.Equals(i.Name, layoutName, StringComparison.OrdinalIgnoreCase));
                layout = item?.GetLayout();
                if (layout == null) throw new Exception($"layout not found: {layoutName}");
            }
            layout ??= LayoutView.Active?.Layout;
            layout ??= Project.Current.GetItems<LayoutProjectItem>().FirstOrDefault()?.GetLayout();
            if (layout == null) throw new Exception("no layout available in this project");

            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var pdf = new PDFFormat { OutputFileName = outPath, Resolution = dpi, DoCompressVectorGraphics = true };
            layout.Export(pdf);

            return new
            {
                layout = layout.Name,
                output = outPath,
                dpi,
                exists = File.Exists(outPath),
                bytes = File.Exists(outPath) ? new FileInfo(outPath).Length : 0
            };
        }

        private static async System.Threading.Tasks.Task<object> DoZoomTo(JsonElement root)
        {
            string layerName = Str(root, "layer");
            if (string.IsNullOrWhiteSpace(layerName)) throw new Exception("missing 'layer'");
            string where = Str(root, "where");
            FeatureLayer Find(Map m) => m?.GetLayersAsFlattenedList().OfType<FeatureLayer>().FirstOrDefault(l => Eq(l.Name, layerName));

            var map = await QueuedTask.Run(() =>
            {
                if (!string.IsNullOrWhiteSpace(Str(root, "map"))) return PickMap(root);
                var active = MapView.Active?.Map;
                if (Find(active) != null) return active;
                return Project.Current.GetItems<MapProjectItem>().Select(m => m.GetMap()).FirstOrDefault(m => Find(m) != null);
            });
            if (map == null) throw new Exception($"feature layer not found in any map: {layerName}");

            // Always zoom in a map tab: with a layout active this would move the layout's map frame.
            await OpenMap(map);
            MapView mv = null;
            for (int i = 0; i < 100 && mv == null; i++)
            {
                if (LayoutView.Active == null && Eq(MapView.Active?.Map?.Name, map.Name)) mv = MapView.Active;
                else await System.Threading.Tasks.Task.Delay(100);
            }
            if (mv == null) throw new Exception($"map {map.Name} could not be opened in a tab");

            return await QueuedTask.Run(() =>
            {
                var layer = Find(map) ?? throw new Exception($"feature layer not found in map {map.Name}: {layerName}");
                var span = TimeSpan.FromSeconds(1.5);
                if (string.IsNullOrWhiteSpace(where))
                    return (object)new { map = map.Name, layer = layer.Name, zoomed = mv.ZoomTo(layer.QueryExtent(), span) };
                long count = layer.Select(new QueryFilter { WhereClause = where }).GetCount();
                return new { map = map.Name, layer = layer.Name, where, selected = count, zoomed = count > 0 && mv.ZoomToSelected(span) };
            });
        }

        private static object DoQuery(JsonElement root)
        {
            string layerName = Str(root, "layer");
            if (string.IsNullOrWhiteSpace(layerName)) throw new Exception("missing 'layer'");
            string where = Str(root, "where");
            int limit = IntOr(root, "limit", 50);

            var map = PickMap(root);
            var layer = map.GetLayersAsFlattenedList().OfType<FeatureLayer>()
                .FirstOrDefault(l => string.Equals(l.Name, layerName, StringComparison.OrdinalIgnoreCase));
            if (layer == null) throw new Exception($"feature layer not found in map {map.Name}: {layerName}");

            var rows = new List<Dictionary<string, object>>();
            var qf = string.IsNullOrWhiteSpace(where) ? null : new QueryFilter { WhereClause = where };
            using (var cursor = layer.Search(qf))
            {
                int n = 0;
                while (cursor.MoveNext())
                {
                    if (limit > 0 && n >= limit) break;
                    n++;
                    using (var row = cursor.Current)
                    {
                        var dict = new Dictionary<string, object>();
                        foreach (var f in row.GetFields())
                        {
                            if (f.FieldType == FieldType.Geometry || f.FieldType == FieldType.Blob ||
                                f.FieldType == FieldType.Raster) continue;
                            dict[f.Name] = row[f.Name];
                        }
                        rows.Add(dict);
                    }
                }
            }
            return new { map = map.Name, layer = layer.Name, where, returned = rows.Count, rows };
        }


        // ---- symbology helpers ----

        private static Map PickMap(JsonElement root)
        {
            Map map = null;
            string mapName = Str(root, "map");
            if (!string.IsNullOrWhiteSpace(mapName))
            {   // a wrong name must not silently fall back to another map
                map = Project.Current.GetItems<MapProjectItem>().FirstOrDefault(m => Eq(m.Name, mapName))?.GetMap();
                return map ?? throw new Exception($"map not found: {mapName}");
            }
            map ??= MapView.Active?.Map;
            map ??= Project.Current.GetItems<MapProjectItem>().FirstOrDefault()?.GetMap();
            if (map == null) throw new Exception("no map available in this project");
            return map;
        }

        private static IEnumerable<object> DescribeSymbolLayers(CIMSymbol sym)
        {
            var list = new List<object>();
            var ml = sym as CIMMultiLayerSymbol;
            if (ml?.SymbolLayers == null) return list;
            for (int i = 0; i < ml.SymbolLayers.Length; i++)
            {
                var sl = ml.SymbolLayers[i];
                string type = sl.GetType().Name; string color = null; double? width = null;
                if (sl is CIMSolidStroke ss) { color = ColorHex(ss.Color); width = ss.Width; }
                else if (sl is CIMSolidFill sf) color = ColorHex(sf.Color);
                else if (sl is CIMVectorMarker vm && vm.MarkerGraphics != null)   // fill color of the marker, else its outline
                    color = vm.MarkerGraphics.Select(g => g.Symbol).OfType<CIMMultiLayerSymbol>().SelectMany(m => m.SymbolLayers ?? Array.Empty<CIMSymbolLayer>())
                        .OrderBy(x => x is CIMSolidFill ? 0 : 1).Select(x => x is CIMSolidFill f ? ColorHex(f.Color) : x is CIMSolidStroke k ? ColorHex(k.Color) : null).FirstOrDefault(x => x != null);
                list.Add(new { index = i, type, color, width, dash = (sl as CIMSolidStroke)?.Effects != null && (sl as CIMSolidStroke).Effects.Length > 0 ? "yes" : "no" });
            }
            return list;
        }

        private static string ColorHex(CIMColor c)
        {
            if (c is CIMRGBColor r) return $"#{(int)r.R:X2}{(int)r.G:X2}{(int)r.B:X2}";
            return c?.GetType().Name;
        }

        private static object DoListLayers(JsonElement root)
        {
            var map = PickMap(root);
            var rows = new List<object>();
            foreach (var l in map.GetLayersAsFlattenedList())
            {
                string rendererType = null; IEnumerable<object> sl = null; List<object> classes = null;
                if (l is FeatureLayer fl)
                {
                    var def = fl.GetDefinition() as CIMFeatureLayer;
                    rendererType = def?.Renderer?.GetType().Name;
                    classes = DescribeClasses(def?.Renderer);
                    if (def?.Renderer is CIMSimpleRenderer sr) sl = DescribeSymbolLayers(sr.Symbol?.Symbol);
                }
                rows.Add(new { name = l.Name, type = l.GetType().Name, visible = l.IsVisible, transparency = l.Transparency, group = (l.Parent as Layer)?.Name, renderer = rendererType, symbolLayers = sl, classes });
            }
            return new { map = map.Name, layers = rows };
        }

        private static CIMColor ParseColor(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) throw new Exception("missing 'color' (hex, e.g. #FF0000)");
            hex = hex.Trim().TrimStart('#');
            if (hex.Length != 6) throw new Exception("color must be 6 hex digits, e.g. #FF0000");
            return CIMColor.CreateRGBColor(Convert.ToInt32(hex.Substring(0, 2), 16),
                Convert.ToInt32(hex.Substring(2, 2), 16), Convert.ToInt32(hex.Substring(4, 2), 16));
        }

        // Recolors a symbol. target: "stroke" (lines/outlines, default), "fill", or "both".
        // symbolLayerIndex (optional) limits the change to one symbol layer.
        private static int ApplyColor(CIMSymbol sym, CIMColor color, string target, double? width, int? onlyIndex, string dash = null)
        {
            int changed = 0;
            var ml = sym as CIMMultiLayerSymbol;
            if (ml?.SymbolLayers == null) return 0;
            for (int i = 0; i < ml.SymbolLayers.Length; i++)
            {
                if (onlyIndex.HasValue && onlyIndex.Value != i) continue;
                var sl = ml.SymbolLayers[i];
                if (sl is CIMSolidStroke ss && target != "fill") { ss.Color = color; if (width.HasValue) ss.Width = width.Value; if (dash != null) SetDash(ss, dash); changed++; }
                else if (sl is CIMSolidFill sf && target != "stroke") { sf.Color = color; changed++; }
                else if (sl is CIMVectorMarker vm && vm.MarkerGraphics != null)
                    foreach (var g in vm.MarkerGraphics) changed += ApplyColor(g.Symbol, color, target == "stroke" ? "both" : target, null, null, dash);
            }
            return changed;
        }

        // dotted = 1 on / 2 off, dashed = 4 on / 3 off (in points, scaled by stroke width); solid removes the effect.
        private static void SetDash(CIMSolidStroke ss, string dash)
        {
            if (dash == "solid") { ss.Effects = null; return; }
            double u = Math.Max(ss.Width, 0.5);
            var tpl = dash == "dotted" ? new double[] { 1 * u, 2 * u } : new double[] { 4 * u, 3 * u };
            ss.Effects = new CIMGeometricEffect[] { new CIMGeometricEffectDashes { DashTemplate = tpl, LineDashEnding = LineDashEnding.NoConstraint, OffsetAlongLine = 0 } };
        }

        private static object DoSetLayerColor(JsonElement root)
        {
            string layerName = Str(root, "layer");
            if (string.IsNullOrWhiteSpace(layerName)) throw new Exception("missing 'layer'");
            var color = ParseColor(Str(root, "color"));
            string target = (Str(root, "target") ?? "stroke").ToLowerInvariant();
            if (target != "stroke" && target != "fill" && target != "both") throw new Exception("target must be stroke|fill|both");
            double? width = null;
            if (root.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number) width = w.GetDouble();
            string dash = Str(root, "dash");
            if (dash != null && dash != "solid" && dash != "dotted" && dash != "dashed") throw new Exception("dash must be solid|dotted|dashed");
            int? idx = null;
            if (root.TryGetProperty("symbol_layer_index", out var si) && si.ValueKind == JsonValueKind.Number) idx = si.GetInt32();

            var map = PickMap(root);
            var fl = map.GetLayersAsFlattenedList().OfType<FeatureLayer>()
                .FirstOrDefault(l => string.Equals(l.Name, layerName, StringComparison.OrdinalIgnoreCase));
            if (fl == null) throw new Exception($"feature layer not found in map {map.Name}: {layerName}");

            var def = (CIMFeatureLayer)fl.GetDefinition();
            if (!(def.Renderer is CIMSimpleRenderer sr))
                throw new Exception($"layer uses {def.Renderer?.GetType().Name}; use set_renderer (type=unique with 'colors', or type=graduated with 'ramp') instead");
            Remember(new Backup { Kind = "layer", Name = fl.Name, Map = map.Name, Json = def.ToJson(), Note = "set_layer_color" });
            var before = DescribeSymbolLayers(sr.Symbol?.Symbol).ToArray();
            int changed = ApplyColor(sr.Symbol?.Symbol, color, target, width, idx, dash);
            if (changed == 0) throw new Exception("no matching symbol layer to recolor (see list_layers symbolLayers)");
            fl.SetDefinition(def);
            return new { map = map.Name, layer = fl.Name, changedSymbolLayers = changed, target, before, after = DescribeSymbolLayers(sr.Symbol?.Symbol).ToArray() };
        }

        private static async System.Threading.Tasks.Task<object> DoRunGp(JsonElement root, GpJob job)
        {
            string tool = Str(root, "tool");
            if (string.IsNullOrWhiteSpace(tool))
                throw new Exception("missing 'tool' (e.g. analysis.Buffer)");

            // Tools that remove data need an explicit opt-in. Enforced here, inside Pro, so it
            // holds for every client. It is a seat belt, not a sandbox: other tools can still edit data.
            bool allowDestructive = root.TryGetProperty("allow_destructive", out var ad) && ad.ValueKind == JsonValueKind.True;
            if (!allowDestructive && System.Text.RegularExpressions.Regex.IsMatch(tool, "delete|truncate|erase_?rows", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new Exception($"'{tool}' can remove data and is blocked by default; ask the user, then pass allow_destructive=true");

            // Never overwrite existing data unless the caller asked for it explicitly.
            bool overwrite = root.TryGetProperty("overwrite", out var ow) && ow.ValueKind == JsonValueKind.True;

            // Positional parameters as a JSON array of strings.
            var values = new List<object>();
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in p.EnumerateArray())
                    values.Add(el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString());
            }

            // Use the NON-modal overload: (tool, values, environments, CancellationToken?,
            // GPToolExecuteEventHandler, flags). The 5-arg CancelableProgressor overload would
            // route through eval_modal (a modal progress dialog) and NRE when called headless.
            var valueArray = Geoprocessing.MakeValueArray(values.ToArray());
            var environments = Geoprocessing.MakeEnvironmentArray(overwriteoutput: overwrite);
            var gpResult = await Geoprocessing.ExecuteToolAsync(
                tool, valueArray, environments,
                job.Cancel.Token,
                (GPToolExecuteEventHandler)((ev, o) => { if (o is string m && m.Length > 0) job.Progress = m; }),
                GPExecuteToolFlags.AddOutputsToMap);

            return new
            {
                tool,
                succeeded = !gpResult.IsFailed && !gpResult.IsCanceled,
                canceled = gpResult.IsCanceled,
                errorCode = gpResult.ErrorCode,
                returnValue = gpResult.ReturnValue,
                outputs = gpResult.Values,
                messages = gpResult.Messages?.Select(m => m.Text).ToArray(),
                errorMessages = gpResult.ErrorMessages?.Select(m => m.Text).ToArray(),
            };
        }

        private static string Str(JsonElement root, string name) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static int IntOr(JsonElement root, string name, int dflt) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : dflt;

        private static string Json(bool ok, object data, string error)
        {
            var obj = new Dictionary<string, object> { ["ok"] = ok };
            if (ok) obj["data"] = data; else obj["error"] = error;
            return JsonSerializer.Serialize(obj);
        }
    }
}
