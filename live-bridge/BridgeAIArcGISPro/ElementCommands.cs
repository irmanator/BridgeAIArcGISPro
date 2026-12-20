// Part of BridgeAIArcGISPro (Apache-2.0). See CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArcGIS.Core.CIM;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;

namespace BridgeAIArcGISPro
{
    // Add, delete, rename, lock, order, align and distribute layout elements; map frame graticules;
    // one edit on several layouts.
    internal static partial class BridgeServer
    {
        // ---------- atomic edits, one or many layouts ----------
        private static long _group;

        /// <summary>Runs an edit so that it is undone as one step, and rolled back if it fails halfway.</summary>
        private static object RunEdit(JsonElement root, Func<JsonElement, object> edit)
        {
            _group++;
            if (!root.TryGetProperty("layouts", out var ls) || ls.ValueKind == JsonValueKind.Null) return Atomic(() => edit(root));
            if (Str(root, "layout") != null) throw new Exception("give 'layout' or 'layouts', not both");

            var all = Project.Current.GetItems<LayoutProjectItem>().Select(i => i.Name).ToList();
            var names = Strings(root, "layouts");
            if (names.Count == 0) throw new Exception("'layouts' is empty");
            if (names.Count == 1 && names[0] == "*") names = all;
            var unknown = names.Where(n => !all.Any(a => Eq(a, n))).ToList();
            if (unknown.Count > 0) throw new Exception($"layout not found: {string.Join(", ", unknown)}; nothing was changed");

            var results = new List<object>(); var errors = new List<string>();
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var node = JsonNode.Parse(root.GetRawText()).AsObject();
                node.Remove("layouts"); node["layout"] = name;
                var one = JsonSerializer.SerializeToElement(node);
                try { results.Add(new { layout = name, ok = true, result = Atomic(() => edit(one)) }); }
                catch (Exception ex) { errors.Add($"{name}: {ex.Message}"); results.Add(new { layout = name, ok = false, error = ex.Message }); }
            }
            if (errors.Count == results.Count) throw new Exception("no layout was changed. " + string.Join(" | ", errors));
            return new { changed = results.Count - errors.Count, failed = errors.Count, results, hint = "undo_last restores all of these layouts in one step" };
        }

        private static object Atomic(Func<object> edit)
        {
            long mark; lock (UndoStack) mark = _seq;
            try { return edit(); }
            catch
            {
                while (true)
                {
                    Backup b;
                    lock (UndoStack)
                    {
                        if (UndoStack.Count == 0 || UndoStack[^1].Seq <= mark) break;
                        b = UndoStack[^1]; UndoStack.RemoveAt(UndoStack.Count - 1);
                    }
                    try { Restore(b); } catch (Exception ex) { Log("rollback: " + ex.Message); }
                }
                throw;
            }
        }

        // ---------- helpers ----------
        private static List<string> Strings(JsonElement root, string name)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var v)) return new List<string>();
            if (v.ValueKind == JsonValueKind.String) return new List<string> { v.GetString() };
            if (v.ValueKind != JsonValueKind.Array) return new List<string>();
            return v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToList();
        }

        private static bool? Bool(JsonElement root, string name) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : (bool?)null;

        private static Layout LayoutByName(string name) =>
            Project.Current.GetItems<LayoutProjectItem>().FirstOrDefault(i => Eq(i.Name, name))?.GetLayout() ?? throw new Exception("layout not found: " + name);

        /// <summary>Millimetres in page units, so defaults also make sense on pages in inches.</summary>
        private static double Mm(Layout layout, double mm) => layout.GetPage().Units is LinearUnit u ? u.ConvertFromMeters(mm / 1000) : mm;

        private static Envelope PageBox(Layout layout) { var pg = layout.GetPage(); return EnvelopeBuilderEx.CreateEnvelope(0, 0, pg.Width, pg.Height); }

        /// <summary>Lower-left corner asked for by place/margin/relative_to, x/y or dx/dy; otherwise the current one.</summary>
        private static (double X, double Y) Target(Layout layout, JsonElement root, double w, double h, double curX, double curY)
        {
            double tx = curX, ty = curY;
            string place = Str(root, "place");
            if (!string.IsNullOrWhiteSpace(place))
            {
                double m = Num(root, "margin") ?? Mm(layout, 10);
                string relName = Str(root, "relative_to");
                var rel = string.IsNullOrWhiteSpace(relName) ? PageBox(layout) : Bounds(FindElement(layout, relName));
                var p = place.ToLowerInvariant().Split('-');
                string vert = p[0], horiz = p.Length > 1 ? p[1] : "center";
                if (p.Length > 2 || !new[] { "top", "center", "bottom" }.Contains(vert) || !new[] { "left", "center", "right" }.Contains(horiz))
                    throw new Exception("place must be top|center|bottom plus -left|-center|-right, e.g. bottom-left, or center");
                tx = horiz == "left" ? rel.XMin + m : horiz == "right" ? rel.XMax - m - w : rel.XMin + (rel.Width - w) / 2;
                ty = vert == "bottom" ? rel.YMin + m : vert == "top" ? rel.YMax - m - h : rel.YMin + (rel.Height - h) / 2;
            }
            if (Num(root, "x") is double x) tx = x;
            if (Num(root, "y") is double y) ty = y;
            if (Num(root, "dx") is double dx) tx = curX + dx;
            if (Num(root, "dy") is double dy) ty = curY + dy;
            return (tx, ty);
        }

        private static MapFrame PickMapFrame(Layout layout, string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
                return FindElement(layout, name) as MapFrame ?? throw new Exception($"{name} is not a map frame");
            var frames = layout.GetElementsAsFlattenedList().OfType<MapFrame>().ToList();
            if (frames.Count == 0) throw new Exception("this layout has no map frame");
            // The main map is normally the largest frame; insets are smaller.
            return frames.OrderByDescending(f => Bounds(f).Width * Bounds(f).Height).First();
        }

        private static T StyleNamed<T>(string name, Func<StyleProjectItem, string, IEnumerable<T>> search) where T : StyleItem
        {
            var styles = Project.Current.GetItems<StyleProjectItem>().ToList();
            var hit = styles.SelectMany(s => search(s, name)).FirstOrDefault(i => Eq(i.Name, name));
            if (hit != null) return hit;
            var names = styles.SelectMany(s => search(s, "")).Select(i => i.Name).Distinct().Take(40);
            throw new Exception($"style not found: {name}. available: [{string.Join(", ", names)}]");
        }

        private static string FreeName(Layout layout, string wanted)
        {
            var used = new HashSet<string>(layout.GetElementsAsFlattenedList().Select(e => e.Name ?? ""), StringComparer.OrdinalIgnoreCase);
            if (!used.Contains(wanted)) return wanted;
            for (int i = 2; ; i++) if (!used.Contains($"{wanted} {i}")) return $"{wanted} {i}";
        }

        /// <summary>Top-level element names from back to front.</summary>
        private static List<string> DrawOrder(Layout layout) => (layout.GetDefinition().Elements ?? Array.Empty<CIMElement>()).Select(e => e.Name).ToList();

        private static string KindOf(Element e) => e switch
        {
            MapFrame => "map_frame",
            TextElement => "text",
            PictureElement => "picture",
            GroupElement => "group",
            Legend => "legend",
            ScaleBar => "scale_bar",
            NorthArrow => "north_arrow",
            _ => e.GetType().Name,
        };

        // ---------- add ----------
        private static object DoAddElement(JsonElement root)
        {
            var layout = PickLayout(root);
            string type = (Str(root, "type") ?? "").ToLowerInvariant();
            string label = type switch
            {
                "text" => "Text", "legend" => "Legend", "scale_bar" => "Scale Bar", "north_arrow" => "North Arrow",
                "line" => "Line", "rectangle" => "Rectangle", "picture" => "Picture", "map_frame" => "Map Frame",
                _ => throw new Exception("type must be text|legend|scale_bar|north_arrow|line|rectangle|picture|map_frame"),
            };
            string name = Str(root, "name");
            if (name == null) name = FreeName(layout, label);
            else if (FreeName(layout, name) != name) throw new Exception($"an element named {name} already exists in {layout.Name}");
            if (type != "line" && Str(root, "place") == null && (Num(root, "x") == null || Num(root, "y") == null))
                throw new Exception("give place (e.g. bottom-left) or both x and y");

            string color = Str(root, "color"), fill = Str(root, "fill_color"), dash = Str(root, "dash");
            if (color != null) ParseColor(color);
            if (fill != null) ParseColor(fill);
            if (dash != null && dash != "solid" && dash != "dotted" && dash != "dashed") throw new Exception("dash must be solid|dotted|dashed");
            var ink = ParseColor(color ?? "#000000");
            double lineWidth = Num(root, "line_width") ?? 1;
            double? w = Num(root, "width"), h = Num(root, "height");
            if (w <= 0 || h <= 0) throw new Exception("width and height must be positive");
            Envelope Frame(double wmm, double hmm) => EnvelopeBuilderEx.CreateEnvelope(0, 0, w ?? Mm(layout, wmm), h ?? Mm(layout, hmm));
            CIMStroke Stroke() { var s = (CIMSolidStroke)SymbolFactory.Instance.ConstructStroke(ink, lineWidth); if (dash != null) SetDash(s, dash); return s; }
            var make = ElementFactory.Instance;

            Element el;
            switch (type)
            {
                case "text":
                    string text = Str(root, "text");
                    if (string.IsNullOrEmpty(text)) throw new Exception("missing 'text'");
                    var ts = SymbolFactory.Instance.ConstructTextSymbol(ink, Num(root, "font_size") ?? 10, Str(root, "font_family") ?? "Arial", Str(root, "font_style") ?? "Regular");
                    string align = (Str(root, "align") ?? "left").ToLowerInvariant();
                    ts.HorizontalAlignment = align switch { "left" => HorizontalAlignment.Left, "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => throw new Exception("align must be left|center|right") };
                    el = w.HasValue   // with a width the text wraps inside a box
                        ? make.CreateTextGraphicElement(layout, TextType.RectangleParagraph, Frame(60, 10), ts, text, name, false)
                        : make.CreateTextGraphicElement(layout, TextType.PointText, MapPointBuilderEx.CreateMapPoint(0, 0), ts, text, name, false);
                    break;
                case "legend":
                    el = make.CreateMapSurroundElement(layout, Frame(60, 60), new LegendInfo { MapFrameName = PickMapFrame(layout, Str(root, "map_frame")).Name }, name, false);
                    break;
                case "scale_bar":
                    var sb = StyleNamed(Str(root, "style") ?? "Alternating Scale Bar 1 Metric", (s, q) => s.SearchScaleBars(q));
                    el = make.CreateMapSurroundElement(layout, Frame(60, 10), new ScaleBarInfo { MapFrameName = PickMapFrame(layout, Str(root, "map_frame")).Name, ScaleBarStyleItem = sb }, name, false);
                    break;
                case "north_arrow":
                    var na = StyleNamed(Str(root, "style") ?? "ArcGIS North 1", (s, q) => s.SearchNorthArrows(q));
                    el = make.CreateMapSurroundElement(layout, Frame(15, 15), new NorthArrowInfo { MapFrameName = PickMapFrame(layout, Str(root, "map_frame")).Name, NorthArrowStyleItem = na }, name, false);
                    break;
                case "line":
                    if (!(Num(root, "x") is double x1 && Num(root, "y") is double y1 && Num(root, "x2") is double x2 && Num(root, "y2") is double y2))
                        throw new Exception("a line needs x, y, x2 and y2");
                    var ends = new[] { MapPointBuilderEx.CreateMapPoint(x1, y1), MapPointBuilderEx.CreateMapPoint(x2, y2) };
                    el = make.CreateGraphicElement(layout, PolylineBuilderEx.CreatePolyline(ends), SymbolFactory.Instance.ConstructLineSymbol(Stroke()), name, false);
                    break;
                case "rectangle":
                    var inside = fill == null ? null : SymbolFactory.Instance.ConstructSolidFill(ParseColor(fill));
                    var poly = new CIMPolygonSymbol { SymbolLayers = inside == null ? new CIMSymbolLayer[] { Stroke() } : new CIMSymbolLayer[] { Stroke(), inside } };
                    el = make.CreateGraphicElement(layout, Frame(40, 20), poly, name, false);
                    break;
                case "picture":
                    string path = Str(root, "path");
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) throw new Exception("picture file not found: " + path);
                    el = make.CreatePictureGraphicElement(layout, Frame(30, 30), Path.GetFullPath(path), name, false);
                    break;
                default:
                    string mapName = Str(root, "map") ?? throw new Exception("missing 'map'");
                    var map = Project.Current.GetItems<MapProjectItem>().FirstOrDefault(m => Eq(m.Name, mapName))?.GetMap() ?? throw new Exception("map not found: " + mapName);
                    el = make.CreateMapFrameElement(layout, Frame(60, 60), map, name, false);
                    break;
            }
            if (el == null) throw new Exception("ArcGIS Pro did not create the element");
            string created = el.Name, layoutName = layout.Name;
            Remember(new Backup
            {
                Kind = "added", Name = created, Layout = layoutName, Note = "add_element",
                Undo = () => { var l = LayoutByName(layoutName); l.DeleteElement(FindElement(l, created)); }
            });

            if (type == "scale_bar") TuneScaleBar(el, root);
            if (type == "legend" && el.GetDefinition() is CIMLegend lg)
            {
                if (Str(root, "text") is string title) { lg.Title = title; lg.ShowTitle = title.Length > 0; }
                el.SetDefinition(lg);
            }
            if (fill != null && type != "rectangle")
            {   // a background, so the map does not show through
                var back = SymbolFactory.Instance.ConstructPolygonSymbol(ParseColor(fill), SimpleFillStyle.Solid, SymbolFactory.Instance.ConstructStroke(ParseColor(fill), 0)).MakeSymbolReference();
                var d = el.GetDefinition();
                if (d is CIMFrameElement fe) { fe.GraphicFrame ??= new CIMGraphicFrame(); fe.GraphicFrame.BackgroundSymbol = back; }
                else if (d is CIMGraphicElement ge && ge.Graphic is CIMParagraphTextGraphic pt) { pt.Frame ??= new CIMGraphicFrame(); pt.Frame.BackgroundSymbol = back; }
                else throw new Exception("fill_color needs a legend, scale bar, north arrow, map frame, rectangle, or a text with a width");
                el.SetDefinition(d);
            }
            if (type != "line")
            {
                var b = Bounds(el);
                var (tx, ty) = Target(layout, root, b.Width, b.Height, b.XMin, b.YMin);
                MoveLowerLeftTo(el, tx, ty);
            }
            return new { layout = layoutName, element = created, type, box = Box(el), outsidePage = OutsidePage(layout, el) };
        }

        private static bool OutsidePage(Layout layout, Element el)
        {
            var b = Bounds(el); var p = PageBox(layout); double t = Mm(layout, 0.1);
            return b.XMin < -t || b.YMin < -t || b.XMax > p.XMax + t || b.YMax > p.YMax + t;
        }

        private static void TuneScaleBar(Element el, JsonElement root)
        {
            if (!(el.GetDefinition() is CIMScaleBar sb)) return;
            string units = (Str(root, "units") ?? "km").ToLowerInvariant();
            (sb.Units, sb.UnitLabel) = units switch
            {
                "km" => (LinearUnit.Kilometers, "km"),
                "m" => (LinearUnit.Meters, "m"),
                "mi" => ((Unit)LinearUnit.Miles, "mi"),
                _ => throw new Exception("units must be km|m|mi"),
            };
            if (Num(root, "divisions") is double n) sb.Divisions = Math.Clamp((int)n, 1, 10);
            if (Num(root, "division") is double d)
            {   // a fixed division length decides the width of the bar
                if (d <= 0) throw new Exception("division must be positive");
                sb.Division = d; sb.FittingStrategy = ScaleBarFittingStrategy.AdjustFrame;
            }
            el.SetDefinition(sb);
        }

        // ---------- delete / rename / lock / show / order ----------
        private static object DoDeleteElements(JsonElement root)
        {
            var layout = PickLayout(root);
            var names = Strings(root, "elements");
            if (names.Count == 0) throw new Exception("missing 'elements'");
            var els = names.Select(n => FindElement(layout, n)).Distinct().ToList();   // all names are checked first
            var locked = els.Where(e => e.IsLocked).Select(e => e.Name).ToList();
            if (locked.Count > 0) throw new Exception($"locked, so not deleted: {string.Join(", ", locked)}. Unlock first with set_element.");
            var frames = els.OfType<MapFrame>().Select(f => f.Name).ToList();
            var orphans = layout.GetElementsAsFlattenedList().OfType<MapSurround>()
                .Where(s => !els.Contains(s) && frames.Any(f => Eq(f, (s.GetDefinition() as CIMMapSurround)?.MapFrame))).Select(s => s.Name).ToList();
            if (orphans.Count > 0) throw new Exception($"these belong to the map frame being deleted: {string.Join(", ", orphans)}. Include them in 'elements' to delete them too.");

            string layoutName = layout.Name, before = layout.GetDefinition().ToJson();
            var gone = els.Select(e => e.Name).ToList();
            Remember(new Backup
            {   // the whole layout definition also brings back the drawing order
                Kind = "deleted", Name = string.Join(", ", gone), Layout = layoutName, Note = "delete_elements", Json = before,
                Undo = () => LayoutByName(layoutName).SetDefinition((CIMLayout)CIMObject.FromJson(before))
            });
            layout.DeleteElements(els);
            return new { layout = layoutName, deleted = gone, remaining = layout.GetElementsAsFlattenedList().Count };
        }

        private static object DoSetElement(JsonElement root)
        {
            var layout = PickLayout(root); var el = FindElement(layout, Str(root, "element"));
            string layoutName = layout.Name, newName = Str(root, "new_name"), order = Str(root, "order")?.ToLowerInvariant();
            bool? locked = Bool(root, "locked"), visible = Bool(root, "visible");
            if (newName == null && order == null && locked == null && visible == null) throw new Exception("give new_name, locked, visible or order");
            if (order != null && order != "front" && order != "back") throw new Exception("order must be front|back");
            string oldName = el.Name; bool wasLocked = el.IsLocked, wasVisible = el.IsVisible;

            if (locked.HasValue || visible.HasValue)
            {
                Remember(new Backup { Kind = "element state", Name = oldName, Layout = layoutName, Note = "set_element",
                    Undo = () => { var e = FindElement(LayoutByName(layoutName), oldName); e.SetLocked(wasLocked); e.SetVisible(wasVisible); } });
                if (visible.HasValue) el.SetVisible(visible.Value);
                if (locked.HasValue) el.SetLocked(locked.Value);
            }
            if (order != null)
            {
                if (!layout.Elements.Contains(el)) throw new Exception($"{oldName} is inside a group; order applies to top-level elements");
                string before = layout.GetDefinition().ToJson();
                Remember(new Backup { Kind = "element order", Name = oldName, Layout = layoutName, Note = "set_element", Json = before,
                    Undo = () => LayoutByName(layoutName).SetDefinition((CIMLayout)CIMObject.FromJson(before)) });
                el.SetTOCPositionAbsolute(layout, order == "front");
            }
            if (newName != null && newName != oldName)
            {
                if (string.IsNullOrWhiteSpace(newName)) throw new Exception("new_name is empty");
                if (!Eq(newName, oldName) && FreeName(layout, newName) != newName) throw new Exception($"an element named {newName} already exists in {layoutName}");
                Remember(new Backup { Kind = "element name", Name = newName, Layout = layoutName, Note = "set_element",
                    Undo = () => { var l = LayoutByName(layoutName); Rename(l, FindElement(l, newName), oldName); } });
                Rename(layout, el, newName);
            }
            return new { layout = layoutName, element = el.Name, renamedFrom = el.Name == oldName ? null : oldName, locked = el.IsLocked, visible = el.IsVisible, drawnAt = DrawOrder(layout).IndexOf(el.Name) + 1, of = layout.Elements.Count };
        }

        /// <summary>Legends, scale bars and north arrows refer to their map frame by name, so keep them attached.</summary>
        private static void Rename(Layout layout, Element el, string newName)
        {
            string old = el.Name;
            var attached = !(el is MapFrame) ? new List<MapSurround>() : layout.GetElementsAsFlattenedList().OfType<MapSurround>()
                .Where(s => Eq((s.GetDefinition() as CIMMapSurround)?.MapFrame, old)).ToList();
            el.SetName(newName);
            foreach (var s in attached)
                if (s.GetDefinition() is CIMMapSurround d && d.MapFrame != newName) { d.MapFrame = newName; s.SetDefinition(d); }
        }

        // ---------- align / distribute ----------
        private static object DoArrangeElements(JsonElement root)
        {
            var layout = PickLayout(root);
            var els = Strings(root, "elements").Select(n => FindElement(layout, n)).Distinct().ToList();
            string align = Str(root, "align")?.ToLowerInvariant(), dist = Str(root, "distribute")?.ToLowerInvariant(), relName = Str(root, "relative_to");
            if (align == null && dist == null) throw new Exception("give align and/or distribute");
            if (align != null && !new[] { "left", "right", "top", "bottom", "center-x", "center-y" }.Contains(align)) throw new Exception("align must be left|right|top|bottom|center-x|center-y");
            if (dist != null && dist != "horizontal" && dist != "vertical") throw new Exception("distribute must be horizontal|vertical");
            double? gap = Num(root, "gap");
            if (els.Count < (align != null && relName != null ? 1 : 2)) throw new Exception("give at least two elements (or one with relative_to)");
            if (dist != null && gap == null && els.Count < 3) throw new Exception("distribute needs at least three elements, or a gap");
            bool moved(string a) => (dist == "horizontal" && (a == "left" || a == "right" || a == "center-x")) || (dist == "vertical" && (a == "top" || a == "bottom" || a == "center-y"));
            if (align != null && moved(align)) throw new Exception($"align={align} and distribute={dist} both set the same direction");

            foreach (var e in els) Remember(new Backup { Kind = "element", Name = e.Name, Layout = layout.Name, Json = e.GetDefinition().ToJson(), Note = "arrange_elements" });
            if (align != null)
            {
                var bs = els.Select(e => Bounds(e)).ToList();
                var rel = relName == null ? EnvelopeBuilderEx.CreateEnvelope(bs.Min(b => b.XMin), bs.Min(b => b.YMin), bs.Max(b => b.XMax), bs.Max(b => b.YMax))
                    : Eq(relName, "page") ? PageBox(layout) : Bounds(FindElement(layout, relName));
                foreach (var e in els)
                {
                    var b = Bounds(e); double x = b.XMin, y = b.YMin;
                    switch (align)
                    {
                        case "left": x = rel.XMin; break;
                        case "right": x = rel.XMax - b.Width; break;
                        case "center-x": x = rel.XMin + (rel.Width - b.Width) / 2; break;
                        case "bottom": y = rel.YMin; break;
                        case "top": y = rel.YMax - b.Height; break;
                        default: y = rel.YMin + (rel.Height - b.Height) / 2; break;
                    }
                    MoveLowerLeftTo(e, x, y);
                }
            }
            double? usedGap = null;
            if (dist == "horizontal")
            {
                var o = els.OrderBy(e => Bounds(e).XMin).ToList(); var first = Bounds(o[0]); var last = Bounds(o[^1]);
                usedGap = gap ?? (last.XMax - first.XMin - o.Sum(e => Bounds(e).Width)) / (o.Count - 1);
                double x = first.XMin; foreach (var e in o) { var b = Bounds(e); MoveLowerLeftTo(e, x, b.YMin); x += b.Width + usedGap.Value; }
            }
            else if (dist == "vertical")
            {   // from the top down, as people read
                var o = els.OrderByDescending(e => Bounds(e).YMax).ToList(); var first = Bounds(o[0]); var last = Bounds(o[^1]);
                usedGap = gap ?? (first.YMax - last.YMin - o.Sum(e => Bounds(e).Height)) / (o.Count - 1);
                double y = first.YMax; foreach (var e in o) { var b = Bounds(e); MoveLowerLeftTo(e, b.XMin, y - b.Height); y -= b.Height + usedGap.Value; }
            }
            return new { layout = layout.Name, gap = usedGap, overlapping = usedGap < 0 ? true : (bool?)null, elements = els.Select(e => new { name = e.Name, box = Box(e), outsidePage = OutsidePage(layout, e) }).ToList() };
        }

        // ---------- graticule ----------
        private static readonly double[] NiceMinutes = { 1 / 60.0, 5 / 60.0, 10 / 60.0, 0.25, 0.5, 1, 2, 5, 10, 15, 20, 30, 60, 120, 300, 600, 900, 1800 };

        private static IEnumerable<CIMExteriorTick> Ticks(CIMMapGrid g) =>
            g is CIMGraticule gr && gr.GridLines != null ? gr.GridLines.SelectMany(l => new[] { l.FromTick, l.ToTick }).Where(t => t != null) : Enumerable.Empty<CIMExteriorTick>();

        private static object DoSetGrid(JsonElement root)
        {
            var layout = PickLayout(root); var mf = PickMapFrame(layout, Str(root, "map_frame"));
            var def = (CIMMapFrame)mf.GetDefinition();
            var backup = new Backup { Kind = "element", Name = mf.Name, Layout = layout.Name, Json = def.ToJson(), Note = "set_grid" };
            if (Bool(root, "remove") == true)
            {
                int n = def.Grids?.Length ?? 0;
                if (n == 0) throw new Exception($"{mf.Name} has no grid");
                Remember(backup); def.Grids = Array.Empty<CIMMapGrid>(); mf.SetDefinition(def);
                return new { layout = layout.Name, mapFrame = mf.Name, removed = n };
            }

            var grid = def.Grids?.OfType<CIMGraticule>().FirstOrDefault(); bool isNew = grid == null;
            double? minutes = Num(root, "interval_minutes");
            if (minutes <= 0 || minutes > 5400) throw new Exception("interval_minutes must be between 0 and 5400");
            var view = mf.GetViewExtent();
            var ext = (Envelope)GeometryEngine.Instance.Project(view, SpatialReferences.WGS84);
            double span = Math.Max(ext.Width, ext.Height) * 60;
            if (isNew)
            {
                string file = Path.Combine(BaseDir, "arcgis-templates", "graticule_30min.json");
                if (!File.Exists(file)) throw new Exception("grid template missing, run install.ps1 again: " + file);
                grid = CIMGraticule.FromJson(JsonNode.Parse(File.ReadAllText(file))["grids"][0].ToJsonString());
                minutes ??= NiceMinutes.FirstOrDefault(m => span / m <= 6, 1800);   // about 3 to 6 lines along the longer side
            }
            if (minutes.HasValue && span / minutes.Value > 100) throw new Exception($"interval_minutes={minutes} would draw about {span / minutes.Value:0} lines; the map spans {span:0} minutes");

            if (minutes.HasValue)
            {
                grid.IsAutoScaled = false;
                foreach (var l in grid.GridLines) if (l.Pattern != null) l.Pattern.Interval = minutes.Value / 60;
            }
            string lineColor = Str(root, "line_color"), dash = Str(root, "dash"); double? lineWidth = Num(root, "line_width");
            if (dash != null && dash != "solid" && dash != "dotted" && dash != "dashed") throw new Exception("dash must be solid|dotted|dashed");
            foreach (var l in grid.GridLines.Where(l => l.ElementType == GridElementType.Line))
                foreach (var s in (l.Symbol?.Symbol as CIMMultiLayerSymbol)?.SymbolLayers?.OfType<CIMSolidStroke>() ?? Enumerable.Empty<CIMSolidStroke>())
                {
                    if (lineColor != null) s.Color = ParseColor(lineColor);
                    if (lineWidth.HasValue) s.Width = lineWidth.Value;
                    if (dash != null) SetDash(s, dash);
                }
            string format = Str(root, "label_format")?.ToLowerInvariant() ?? (isNew ? "dm" : null); string color = Str(root, "color"); string sample = null;
            if (color != null) ParseColor(color);
            if (isNew)   // latitude labels run along the side, so they also fit a narrow page margin
                foreach (var l in grid.GridLines.Where(l => l.GridLineOrientation == GridLineOrientation.EastWest))
                    foreach (var e in new[] { l.FromTick?.GridEndpoint, l.ToTick?.GridEndpoint }.Where(e => e != null)) e.DrawLabelsParallel = true;
            foreach (var t in Ticks(grid))
                if (t.GridEndpoint?.GridLabelTemplate is CIMSimpleGridLabelTemplate tpl)
                {
                    if (format != null) tpl.DynamicStringTemplate = LabelTemplate(format);
                    if (tpl.Symbol?.Symbol is CIMTextSymbol txt) StyleText(txt, root, color);
                    if (Num(root, "label_offset") is double off) t.GridEndpoint.Offset = off;
                    sample ??= tpl.DynamicStringTemplate;
                }
            Remember(backup);
            def.Grids = new CIMMapGrid[] { grid }.Concat((def.Grids ?? Array.Empty<CIMMapGrid>()).Where(g => !(g is CIMGraticule))).ToArray();
            mf.SetDefinition(def);
            return new { layout = layout.Name, mapFrame = mf.Name, added = isNew, intervalMinutes = Math.Round((grid.GridLines[0].Pattern?.Interval ?? 0) * 60, 6), mapSpanMinutes = Math.Round(span, 2), labelTemplate = sample };
        }
    }
}
