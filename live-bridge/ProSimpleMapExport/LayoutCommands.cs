// Added in this fork of Jasper0122/CLI-Anything-Arcgis-Pro (Apache-2.0). See CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ArcGIS.Core.CIM;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;

namespace ProSimpleMapExport
{
    // Layout-focused toolkit: inspect/move/resize elements, text + label styling,
    // generic CIM get/set, undo (own backup stack) and save.
    internal static partial class BridgeServer
    {
        // ---------- undo stack ----------
        private class Backup { public string Kind, Name, Layout, Map, Json, Note; public DateTime At; }
        private static readonly List<Backup> UndoStack = new List<Backup>();

        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static void Remember(Backup b)
        {
            b.At = DateTime.Now;
            lock (UndoStack) { UndoStack.Add(b); if (UndoStack.Count > 100) UndoStack.RemoveAt(0); }
            try
            {
                var dir = Path.Combine(BaseDir, "arcgis-undo"); Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, $"{b.At:yyyyMMdd_HHmmss_fff}_{b.Kind}.json"),
                    JsonSerializer.Serialize(new { b.Kind, b.Name, b.Layout, b.Map, b.Note, b.Json }));
            }
            catch { }
        }

        // ---------- lookup helpers ----------
        private static Layout PickLayout(JsonElement root)
        {
            string name = Str(root, "layout");
            Layout layout = null;
            if (!string.IsNullOrWhiteSpace(name))
                layout = Project.Current.GetItems<LayoutProjectItem>().FirstOrDefault(i => Eq(i.Name, name))?.GetLayout();
            else
            {
                layout = LayoutView.Active?.Layout;
                layout ??= Project.Current.GetItems<LayoutProjectItem>().FirstOrDefault()?.GetLayout();
            }
            if (layout == null) throw new Exception(string.IsNullOrWhiteSpace(name) ? "no layout in this project" : $"layout not found: {name}");
            return layout;
        }

        private static Element FindElement(Layout layout, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new Exception("missing 'element'");
            var all = layout.GetElementsAsFlattenedList().ToList();
            var m = all.Where(e => Eq(e.Name, name)).ToList();
            if (m.Count == 1) return m[0];
            if (m.Count > 1) throw new Exception($"element name is ambiguous ({m.Count} matches): {name}");
            var hint = all.Where(e => e.Name != null && e.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).Select(e => e.Name).Take(8);
            throw new Exception($"element not found: {name}. similar: [{string.Join(", ", hint)}]");
        }

        private static FeatureLayer FindFeatureLayer(JsonElement root, out Map map)
        {
            string layerName = Str(root, "layer");
            if (string.IsNullOrWhiteSpace(layerName)) throw new Exception("missing 'layer'");
            map = PickMap(root);
            var fl = map.GetLayersAsFlattenedList().OfType<FeatureLayer>().FirstOrDefault(l => Eq(l.Name, layerName));
            if (fl == null) throw new Exception($"feature layer not found in map {map.Name}: {layerName}");
            return fl;
        }

        private static double? Num(JsonElement root, string name) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : (double?)null;

        private static object Box(Element e)
        {
            var b = e.GetBounds();
            return new { x = Math.Round(b.XMin, 3), y = Math.Round(b.YMin, 3), width = Math.Round(b.Width, 3), height = Math.Round(b.Height, 3) };
        }

        // text graphics come as CIMTextGraphic (point text) or CIMParagraphTextGraphic (box text, e.g. made by ArcPy)
        private static CIMTextSymbol TextSym(CIMGraphic g) =>
            g is CIMTextGraphic t ? t.Symbol?.Symbol as CIMTextSymbol : g is CIMParagraphTextGraphic p ? p.Symbol?.Symbol as CIMTextSymbol : null;
        private static string TextOf(CIMGraphic g) => g is CIMTextGraphic t ? t.Text : g is CIMParagraphTextGraphic p ? p.Text : null;
        private static void SetTextOf(CIMGraphic g, string s) { if (g is CIMTextGraphic t) t.Text = s; else if (g is CIMParagraphTextGraphic p) p.Text = s; }

        // ---------- read ----------
        private static object DoListLayouts(JsonElement root)
        {
            var rows = new List<object>();
            foreach (var item in Project.Current.GetItems<LayoutProjectItem>())
            {
                var l = item.GetLayout();
                var pg = l.GetPage();
                rows.Add(new { name = l.Name, pageWidth = pg.Width, pageHeight = pg.Height, units = pg.Units.ToString(), isActive = LayoutView.Active?.Layout?.Name == l.Name });
            }
            return new { layouts = rows, note = "layout coordinates: origin = lower-left of page, in page units" };
        }

        private static object DoListElements(JsonElement root)
        {
            var layout = PickLayout(root);
            var rows = new List<object>();
            foreach (var e in layout.GetElementsAsFlattenedList())
            {
                string type = e.GetType().Name; string text = null; double? fontSize = null; string font = null; string map = null; double? scale = null;
                if (e is TextElement te && te.GetDefinition() is CIMGraphicElement ge && TextSym(ge.Graphic) != null)
                {
                    text = TextOf(ge.Graphic); var ts = TextSym(ge.Graphic);
                    fontSize = ts?.Height; font = ts?.FontFamilyName + (string.IsNullOrEmpty(ts?.FontStyleName) ? "" : " " + ts.FontStyleName);
                }
                if (e is MapFrame mf) { map = mf.Map?.Name; scale = mf.Camera?.Scale; }
                rows.Add(new { name = e.Name, type, box = Box(e), text, fontSize, font, map, scale });
            }
            var pg = layout.GetPage();
            return new { layout = layout.Name, pageWidth = pg.Width, pageHeight = pg.Height, elements = rows };
        }

        // ---------- move / resize ----------
        private static void MoveLowerLeftTo(Element e, double x, double y)
        {
            var b = e.GetBounds();
            e.SetX(e.GetX() + (x - b.XMin));
            e.SetY(e.GetY() + (y - b.YMin));
        }

        private static object DoMoveElement(JsonElement root)
        {
            var layout = PickLayout(root); var el = FindElement(layout, Str(root, "element"));
            var before = Box(el); var b = el.GetBounds();
            double tx = b.XMin, ty = b.YMin;
            string place = Str(root, "place");
            if (!string.IsNullOrWhiteSpace(place))
            {
                double margin = Num(root, "margin") ?? 10;
                Envelope rel; string relName = Str(root, "relative_to");
                if (string.IsNullOrWhiteSpace(relName)) { var pg = layout.GetPage(); rel = EnvelopeBuilderEx.CreateEnvelope(0, 0, pg.Width, pg.Height); }
                else rel = FindElement(layout, relName).GetBounds();
                double left = rel.XMin + margin, right = rel.XMax - margin - b.Width, bottom = rel.YMin + margin, top = rel.YMax - margin - b.Height;
                switch (place.ToLowerInvariant())
                {
                    case "bottom-left": tx = left; ty = bottom; break;
                    case "bottom-right": tx = right; ty = bottom; break;
                    case "top-left": tx = left; ty = top; break;
                    case "top-right": tx = right; ty = top; break;
                    case "center": tx = rel.XMin + (rel.Width - b.Width) / 2; ty = rel.YMin + (rel.Height - b.Height) / 2; break;
                    case "bottom-center": tx = rel.XMin + (rel.Width - b.Width) / 2; ty = bottom; break;
                    case "top-center": tx = rel.XMin + (rel.Width - b.Width) / 2; ty = top; break;
                    default: throw new Exception("place must be bottom-left|bottom-right|top-left|top-right|center|bottom-center|top-center");
                }
            }
            if (Num(root, "x") is double x) tx = x;
            if (Num(root, "y") is double y) ty = y;
            if (Num(root, "dx") is double dx) tx = b.XMin + dx;
            if (Num(root, "dy") is double dy) ty = b.YMin + dy;
            Remember(new Backup { Kind = "element", Name = el.Name, Layout = layout.Name, Json = el.GetDefinition().ToJson(), Note = "move_element" });
            MoveLowerLeftTo(el, tx, ty);
            return new { layout = layout.Name, element = el.Name, before, after = Box(el) };
        }

        private static object DoResizeElement(JsonElement root)
        {
            var layout = PickLayout(root); var el = FindElement(layout, Str(root, "element"));
            var before = Box(el); var b0 = el.GetBounds();
            double? w = Num(root, "width"), h = Num(root, "height"), pct = Num(root, "scale_pct");
            if (w == null && h == null && pct == null) throw new Exception("give width and/or height (page units) or scale_pct");
            if (pct.HasValue) { w = b0.Width * pct.Value / 100; h = b0.Height * pct.Value / 100; }
            Remember(new Backup { Kind = "element", Name = el.Name, Layout = layout.Name, Json = el.GetDefinition().ToJson(), Note = "resize_element" });
            if (w.HasValue) el.SetWidth(w.Value);
            if (h.HasValue) el.SetHeight(h.Value);
            MoveLowerLeftTo(el, b0.XMin, b0.YMin);   // keep lower-left corner fixed
            return new { layout = layout.Name, element = el.Name, before, after = Box(el) };
        }

        // ---------- text / label styling ----------
        private static CIMTextSymbol StyleText(CIMTextSymbol ts, JsonElement root, string newColor)
        {
            double? size = Num(root, "font_size"), delta = Num(root, "font_size_delta");
            if (size.HasValue) ts.Height = size.Value;
            if (delta.HasValue) ts.Height = Math.Max(1, ts.Height + delta.Value);
            string fam = Str(root, "font_family"); if (fam != null) ts.FontFamilyName = fam;
            string sty = Str(root, "font_style"); if (sty != null) ts.FontStyleName = sty;
            if (newColor != null && ts.Symbol != null) ApplyColor(ts.Symbol, ParseColor(newColor), "fill", null, null);
            return ts;
        }

        private static object DoSetTextStyle(JsonElement root)
        {
            var layout = PickLayout(root); var el = FindElement(layout, Str(root, "element"));
            if (!(el is TextElement) || !(el.GetDefinition() is CIMGraphicElement ge) || TextSym(ge.Graphic) == null)
                throw new Exception($"{el.Name} is not a text element");
            var ts = TextSym(ge.Graphic);
            if (Str(root, "color") != null) ParseColor(Str(root, "color"));   // validate first
            Remember(new Backup { Kind = "element", Name = el.Name, Layout = layout.Name, Json = ge.ToJson(), Note = "set_text_style" });
            double was = ts.Height;
            string text = Str(root, "text"); if (text != null) SetTextOf(ge.Graphic, text);
            StyleText(ts, root, Str(root, "color"));
            el.SetDefinition(ge);
            return new { layout = layout.Name, element = el.Name, text = TextOf(ge.Graphic), fontSizeBefore = was, fontSizeAfter = ts.Height, font = ts.FontFamilyName + " " + ts.FontStyleName };
        }

        private static object DoSetLayerLabels(JsonElement root)
        {
            var fl = FindFeatureLayer(root, out var map);
            var def = (CIMFeatureLayer)fl.GetDefinition();
            if (Str(root, "color") != null) ParseColor(Str(root, "color"));   // validate first
            Remember(new Backup { Kind = "layer", Name = fl.Name, Map = map.Name, Json = def.ToJson(), Note = "set_layer_labels" });
            if (root.TryGetProperty("show", out var sh) && (sh.ValueKind == JsonValueKind.True || sh.ValueKind == JsonValueKind.False)) def.LabelVisibility = sh.GetBoolean();
            string only = Str(root, "label_class");
            var report = new List<object>();
            if (def.LabelClasses != null)
                foreach (var lc in def.LabelClasses)
                {
                    if (only != null && !Eq(lc.Name, only)) continue;
                    var ts = lc.TextSymbol?.Symbol as CIMTextSymbol; if (ts == null) continue;
                    double was = ts.Height; StyleText(ts, root, Str(root, "color"));
                    report.Add(new { labelClass = lc.Name, fontSizeBefore = was, fontSizeAfter = ts.Height });
                }
            fl.SetDefinition(def);
            return new { map = map.Name, layer = fl.Name, labelsVisible = def.LabelVisibility, classes = report };
        }

        // ---------- generic CIM ----------
        private static object ResolveTarget(JsonElement root, out string kind, out string name, out string layoutName, out string mapName)
        {
            kind = (Str(root, "kind") ?? "").ToLowerInvariant(); name = Str(root, "name"); layoutName = null; mapName = null;
            if (kind == "layer") { var fl = FindFeatureLayerAny(root, name, out var m); mapName = m.Name; return fl; }
            if (kind == "element") { var lay = PickLayout(root); layoutName = lay.Name; return FindElement(lay, name); }
            if (kind == "layout") { var lay = PickLayout(root); layoutName = lay.Name; name = lay.Name; return lay; }
            throw new Exception("kind must be layer|element|layout");
        }
        private static Layer FindFeatureLayerAny(JsonElement root, string name, out Map map)
        {
            map = PickMap(root);
            var l = map.GetLayersAsFlattenedList().FirstOrDefault(x => Eq(x.Name, name));
            if (l == null) throw new Exception($"layer not found in map {map.Name}: {name}");
            return l;
        }

        private static object DoGetDefinition(JsonElement root)
        {
            var t = ResolveTarget(root, out var kind, out var name, out var lay, out var map);
            string json = t is Layer l ? l.GetDefinition().ToJson() : t is Element e ? e.GetDefinition().ToJson() : ((Layout)t).GetDefinition().ToJson();
            int max = (int)(Num(root, "max_chars") ?? 30000); bool cut = json.Length > max;
            return new { kind, name, layout = lay, map, length = json.Length, truncated = cut, json = cut ? json.Substring(0, max) : json };
        }

        private static object DoSetDefinition(JsonElement root)
        {
            var t = ResolveTarget(root, out var kind, out var name, out var lay, out var map);
            string json = Str(root, "json"); string file = Str(root, "json_file");
            if (!string.IsNullOrWhiteSpace(file))
            {
                var full = Path.GetFullPath(file, BaseDir);   // relative paths start at BaseDir
                if (!full.StartsWith(BaseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("json_file must be inside " + BaseDir);
                json = File.ReadAllText(full);
            }
            if (string.IsNullOrWhiteSpace(json)) throw new Exception("missing 'json' or 'json_file'");
            string before = t is Layer l0 ? l0.GetDefinition().ToJson() : t is Element e0 ? e0.GetDefinition().ToJson() : ((Layout)t).GetDefinition().ToJson();
            if (root.TryGetProperty("merge", out var mg) && mg.ValueKind == JsonValueKind.True)
            {   // merge: top-level keys of the patch replace those of the current definition
                var baseNode = System.Text.Json.Nodes.JsonNode.Parse(before) as System.Text.Json.Nodes.JsonObject;
                var patch = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject;
                if (baseNode == null || patch == null) throw new Exception("merge needs JSON objects");
                foreach (var kv in patch.ToList()) { patch.Remove(kv.Key); baseNode[kv.Key] = kv.Value; }
                json = baseNode.ToJsonString();
            }
            var obj = CIMObject.FromJson(json);
            if ((t is Layer && !(obj is CIMBaseLayer)) || (t is Element && !(obj is CIMElement)) || (t is Layout && !(obj is CIMLayout)))
                throw new Exception($"JSON type does not match kind={kind}");
            Remember(new Backup { Kind = kind, Name = name, Layout = lay, Map = map, Json = before, Note = "set_definition" });
            if (t is Layer l) l.SetDefinition((CIMBaseLayer)obj);
            else if (t is Element e) e.SetDefinition((CIMElement)obj);
            else ((Layout)t).SetDefinition((CIMLayout)obj);
            return new { kind, name, applied = true, hint = "undo_last restores the previous definition" };
        }

        // ---------- undo / save / open ----------
        private static object DoUndoLast(JsonElement root)
        {
            Backup b;
            lock (UndoStack) { if (UndoStack.Count == 0) throw new Exception("nothing to undo (stack is per Pro session)"); b = UndoStack[UndoStack.Count - 1]; UndoStack.RemoveAt(UndoStack.Count - 1); }
            var obj = CIMObject.FromJson(b.Json);
            if (b.Kind == "layer")
            {
                var map = Project.Current.GetItems<MapProjectItem>().FirstOrDefault(m => Eq(m.Name, b.Map))?.GetMap() ?? throw new Exception("map not found: " + b.Map);
                var lyr = map.GetLayersAsFlattenedList().FirstOrDefault(x => Eq(x.Name, b.Name)) ?? throw new Exception("layer not found: " + b.Name);
                lyr.SetDefinition((CIMBaseLayer)obj);
            }
            else
            {
                var layout = Project.Current.GetItems<LayoutProjectItem>().FirstOrDefault(i => Eq(i.Name, b.Layout))?.GetLayout() ?? throw new Exception("layout not found: " + b.Layout);
                if (b.Kind == "layout") layout.SetDefinition((CIMLayout)obj);
                else FindElement(layout, b.Name).SetDefinition((CIMElement)obj);
            }
            int left; lock (UndoStack) left = UndoStack.Count;
            return new { restored = b.Kind + ":" + b.Name, undid = b.Note, at = b.At.ToString("HH:mm:ss"), remaining = left };
        }

        private static object DoSaveProject()
        {
            // Project.SaveAsync must be started on the UI thread.
            var task = System.Windows.Application.Current.Dispatcher.Invoke(() => Project.Current.SaveAsync());
            return new { saved = task.GetAwaiter().GetResult(), project = Project.Current.Name };
        }

        private static async System.Threading.Tasks.Task OnUi(Func<System.Threading.Tasks.Task> action) =>
            await await System.Windows.Application.Current.Dispatcher.InvokeAsync(action);

        private static async System.Threading.Tasks.Task<object> DoOpenMap(JsonElement root)
        {
            var map = await QueuedTask.Run(() => PickMap(root));
            return new { opened = map.Name, reused = await OpenMap(map) };
        }

        /// <summary>Show the map in a tab; true when an open tab was reused.</summary>
        private static async System.Threading.Tasks.Task<bool> OpenMap(Map map)
        {
            bool reused = false;
            await OnUi(() =>
            {
                var open = FrameworkApplication.Panes.OfType<IMapPane>().FirstOrDefault(p => Eq(p.MapView?.Map?.Name, map.Name)) as Pane;
                if (open == null) return FrameworkApplication.Panes.CreateMapPaneAsync(map);
                open.Activate(); reused = true; return System.Threading.Tasks.Task.CompletedTask;
            });
            return reused;
        }

        private static async System.Threading.Tasks.Task<object> DoOpenLayout(JsonElement root)
        {
            var layout = await QueuedTask.Run(() => PickLayout(root)); bool reused = false;
            await OnUi(() =>
            {   // reuse an open tab instead of adding a second one
                var open = FrameworkApplication.Panes.OfType<ILayoutPane>().FirstOrDefault(p => Eq(p.LayoutView?.Layout?.Name, layout.Name)) as Pane;
                if (open == null) return FrameworkApplication.Panes.CreateLayoutPaneAsync(layout);
                open.Activate(); reused = true; return System.Threading.Tasks.Task.CompletedTask;
            });
            return new { opened = layout.Name, reused };
        }
    }
}
