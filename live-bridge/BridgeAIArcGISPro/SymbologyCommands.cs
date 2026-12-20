// Part of BridgeAIArcGISPro (Apache-2.0). See CHANGES.md.
using System;
using System.Collections.Generic;
using System.Globalization;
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
    // Renderers (single, unique values, graduated colors), layer order/visibility/transparency,
    // and layout styles that can be reused on other layouts.
    internal static partial class BridgeServer
    {
        private const int MaxClasses = 100;
        // Paul Tol's "bright" and "muted" qualitative schemes: distinguishable with color vision deficiency.
        private static readonly string[] Palette = { "#4477AA", "#EE6677", "#228833", "#CCBB44", "#66CCEE", "#AA3377", "#332288", "#DDCC77", "#117733", "#882255", "#44AA99", "#999933", "#CC6677", "#88CCEE", "#BBBBBB" };

        private static string LabelTemplate(string format) => format switch
        {
            "dms" => "<dyn type=\"grid\" units=\"dms\" decimalPlaces=\"0\" showDirections=\"true\" showZeroMinutes=\"true\" showZeroSeconds=\"true\"/>",
            "dm" => "<dyn type=\"grid\" units=\"ddm\" decimalPlaces=\"0\" showDirections=\"true\" showZeroMinutes=\"true\"/>",
            "dd" => "<dyn type=\"grid\" units=\"dd\" decimalPlaces=\"2\" showDirections=\"true\"/>",
            _ => throw new Exception("label_format must be dms|dm|dd"),
        };

        private static Dictionary<string, string> StringMap(JsonElement root, string name)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object)
                foreach (var p in v.EnumerateObject()) map[p.Name] = p.Value.ToString();
            return map;
        }

        // ---------- renderers ----------
        private static string ColorTarget(FeatureLayer fl) => fl.ShapeType == esriGeometryType.esriGeometryPolyline || fl.ShapeType == esriGeometryType.esriGeometryLine ? "stroke" : "fill";

        private static CIMSymbolReference NewSymbol(FeatureLayer fl, CIMColor color, double? width, CIMColor outline)
        {
            var f = SymbolFactory.Instance;
            CIMSymbol s = ColorTarget(fl) == "stroke" ? f.ConstructLineSymbol(color, width ?? 1.5)
                : fl.ShapeType == esriGeometryType.esriGeometryPolygon ? f.ConstructPolygonSymbol(color, SimpleFillStyle.Solid, f.ConstructStroke(outline ?? ParseColor("#828282"), width ?? 0.4))
                : f.ConstructPointSymbol(color, width ?? 6);
            return s.MakeSymbolReference();
        }

        private static string FieldName(FeatureLayer fl, string field)
        {
            var all = fl.GetFieldDescriptions();
            var hit = all.FirstOrDefault(d => Eq(d.Name, field)) ?? all.FirstOrDefault(d => Eq(d.Alias, field));
            return hit?.Name ?? throw new Exception($"field not found in {fl.Name}: {field}. available: [{string.Join(", ", all.Select(d => d.Name))}]");
        }

        private static string ValueOf(CIMUniqueValueClass c) => string.Join(", ", c.Values?.Select(v => string.Join("|", v.FieldValues ?? Array.Empty<string>())) ?? Array.Empty<string>());

        private static List<object> DescribeClasses(CIMRenderer r) =>
            r is CIMUniqueValueRenderer u ? (u.Groups ?? Array.Empty<CIMUniqueValueGroup>()).SelectMany(g => g.Classes ?? Array.Empty<CIMUniqueValueClass>())
                .Select(c => (object)new { value = ValueOf(c), label = c.Label, color = SymbolColor(c.Symbol) }).ToList()
            : r is CIMClassBreaksRenderer b ? (b.Breaks ?? Array.Empty<CIMClassBreak>()).Select(c => (object)new { upTo = c.UpperBound, label = c.Label, color = SymbolColor(c.Symbol) }).ToList()
            : null;

        private static string SymbolColor(CIMSymbolReference s) => Paint(s?.Symbol).OrderBy(p => p.Fill ? 0 : 1).Select(p => p.Hex).FirstOrDefault();
        private static IEnumerable<(bool Fill, string Hex)> Paint(CIMSymbol s)
        {
            foreach (var l in (s as CIMMultiLayerSymbol)?.SymbolLayers ?? Array.Empty<CIMSymbolLayer>())
                if (l is CIMSolidFill f) yield return (true, ColorHex(f.Color));
                else if (l is CIMSolidStroke k) yield return (false, ColorHex(k.Color));
                else if (l is CIMVectorMarker m) foreach (var x in (m.MarkerGraphics ?? Array.Empty<CIMMarkerGraphic>()).SelectMany(g => Paint(g.Symbol))) yield return x;
        }

        private static CIMColor Blend(IReadOnlyList<CIMColor> stops, double t)
        {
            if (stops.Count == 1) return stops[0];
            double p = t * (stops.Count - 1); int i = Math.Min((int)p, stops.Count - 2); double f = p - i;
            var a = (CIMRGBColor)stops[i]; var b = (CIMRGBColor)stops[i + 1];
            return CIMColor.CreateRGBColor(Math.Round(a.R + (b.R - a.R) * f), Math.Round(a.G + (b.G - a.G) * f), Math.Round(a.B + (b.B - a.B) * f));
        }

        private static object DoSetRenderer(JsonElement root)
        {
            var fl = FindFeatureLayer(root, out var map);
            string type = (Str(root, "type") ?? "").ToLowerInvariant();
            string before = fl.GetDefinition().ToJson();
            double? width = Num(root, "width");
            var outline = Str(root, "outline_color") is string oc ? ParseColor(oc) : null;
            CIMRenderer result = type switch
            {
                "single" => new CIMSimpleRenderer { Symbol = NewSymbol(fl, ParseColor(Str(root, "color")), width, outline), Label = Str(root, "label") ?? "" },
                "unique" => UniqueValues(fl, root, width, outline),
                "graduated" => GraduatedColors(fl, root, width, outline),
                _ => throw new Exception("type must be single|unique|graduated"),
            };
            Remember(new Backup { Kind = "layer", Name = fl.Name, Map = map.Name, Json = before, Note = "set_renderer" });
            fl.SetRenderer(result);
            var now = fl.GetRenderer();
            return new { map = map.Name, layer = fl.Name, renderer = now.GetType().Name, classes = DescribeClasses(now) };
        }

        private static CIMRenderer UniqueValues(FeatureLayer fl, JsonElement root, double? width, CIMColor outline)
        {
            var colors = StringMap(root, "colors"); var labels = StringMap(root, "labels");
            foreach (var c in colors.Values) ParseColor(c);
            CIMUniqueValueRenderer r; bool fresh = Str(root, "field") != null;
            if (fresh)
            {
                string field = FieldName(fl, Str(root, "field"));
                var def = new UniqueValueRendererDefinition(new List<string> { field }) { ValuesLimit = MaxClasses + 1 };
                r = fl.CreateRenderer(def) as CIMUniqueValueRenderer ?? throw new Exception("ArcGIS Pro could not build unique values for " + field);
                if (Bool(root, "show_others") is bool others) r.UseDefaultSymbol = others;
            }
            else r = fl.GetRenderer() as CIMUniqueValueRenderer ?? throw new Exception("missing 'field': this layer does not use unique values yet");

            var classes = (r.Groups ?? Array.Empty<CIMUniqueValueGroup>()).SelectMany(g => g.Classes ?? Array.Empty<CIMUniqueValueClass>()).ToList();
            if (classes.Count == 0) throw new Exception("this field has no values to show");
            if (fresh && classes.Count > MaxClasses) throw new Exception($"more than {MaxClasses} different values; pick another field or use type=graduated");
            CIMUniqueValueClass Find(string key) => classes.FirstOrDefault(c => Eq(ValueOf(c), key)) ?? classes.FirstOrDefault(c => Eq(c.Label, key));
            var unknown = colors.Keys.Concat(labels.Keys).Where(k => Find(k) == null).Distinct().ToList();
            if (unknown.Count > 0) throw new Exception($"no such value: {string.Join(", ", unknown)}. values: [{string.Join(", ", classes.Take(40).Select(ValueOf))}]");

            var palette = Strings(root, "palette"); if (palette.Count == 0 && fresh) palette = Palette.ToList();
            for (int i = 0; i < classes.Count; i++)
                if (palette.Count > 0) classes[i].Symbol = NewSymbol(fl, ParseColor(palette[i % palette.Count]), width, outline);
            foreach (var kv in colors)
            {
                var c = Find(kv.Key);
                if (fresh || width.HasValue || outline != null) c.Symbol = NewSymbol(fl, ParseColor(kv.Value), width, outline);
                else if (ApplyColor(c.Symbol?.Symbol, ParseColor(kv.Value), ColorTarget(fl), null, null) == 0) c.Symbol = NewSymbol(fl, ParseColor(kv.Value), null, null);
            }
            foreach (var (c, text) in labels.Select(kv => (Find(kv.Key), kv.Value)).ToList()) c.Label = text;
            return r;
        }

        private static CIMRenderer GraduatedColors(FeatureLayer fl, JsonElement root, double? width, CIMColor outline)
        {
            var ramp = Strings(root, "ramp").Select(ParseColor).ToList();
            var bounds = root.TryGetProperty("breaks", out var bv) && bv.ValueKind == JsonValueKind.Array ? bv.EnumerateArray().Select(x => x.GetDouble()).ToList() : null;
            CIMClassBreaksRenderer r; bool fresh = Str(root, "field") != null;
            if (fresh)
            {
                string field = FieldName(fl, Str(root, "field"));
                string kind = fl.GetFieldDescriptions().First(d => d.Name == field).Type.ToString();
                if (!new[] { "SmallInteger", "Integer", "BigInteger", "Single", "Double" }.Contains(kind)) throw new Exception($"{field} is a {kind} field; graduated colors need a numeric field (use type=unique for text)");
                if (bounds != null && (bounds.Count == 0 || bounds.Zip(bounds.Skip(1), (a, b) => b <= a).Any(x => x))) throw new Exception("breaks must be increasing upper bounds");
                int n = bounds?.Count ?? IntOr(root, "classes", 5);
                if (n < 2 || n > 32) throw new Exception("classes must be 2 to 32");
                var method = (Str(root, "method") ?? "natural").ToLowerInvariant() switch
                {
                    "natural" => ClassificationMethod.NaturalBreaks,
                    "quantile" => ClassificationMethod.Quantile,
                    "equal" => ClassificationMethod.EqualInterval,
                    _ => throw new Exception("method must be natural|quantile|equal"),
                };
                var def = new GraduatedColorsRendererDefinition(field, method, n, null);
                r = fl.CreateRenderer(def) as CIMClassBreaksRenderer ?? throw new Exception($"ArcGIS Pro could not classify {field}; is it numeric?");
                if (ramp.Count == 0) ramp = new[] { "#FFFFCC", "#A1DAB4", "#41B6C4", "#2C7FB8", "#253494" }.Select(ParseColor).ToList();
                if (bounds != null)
                {
                    r.ClassificationMethod = ClassificationMethod.Manual;
                    r.Breaks = bounds.Select(b => new CIMClassBreak { UpperBound = b }).ToArray();
                }
            }
            else
            {
                r = fl.GetRenderer() as CIMClassBreaksRenderer ?? throw new Exception("missing 'field': this layer does not use graduated colors yet");
                if (bounds != null) throw new Exception("give 'field' together with 'breaks'");
            }
            if (r.Breaks == null || r.Breaks.Length == 0) throw new Exception("this field has no numeric values to classify");

            for (int i = 0; i < r.Breaks.Length; i++)
                if (ramp.Count > 0) r.Breaks[i].Symbol = NewSymbol(fl, Blend(ramp, r.Breaks.Length == 1 ? 0 : (double)i / (r.Breaks.Length - 1)), width, outline);
            if (fresh || Num(root, "decimals") != null)
            {
                string f = "N" + Math.Clamp(IntOr(root, "decimals", 0), 0, 6); var ci = CultureInfo.CurrentCulture; double lo = r.MinimumBreak;
                for (int i = 0; i < r.Breaks.Length; i++)
                {   // after the first class the lower bound itself belongs to the class before
                    double hi = r.Breaks[i].UpperBound;
                    r.Breaks[i].Label = lo >= hi ? "≤ " + hi.ToString(f, ci) : $"{(i == 0 ? "" : "> ")}{lo.ToString(f, ci)} – {hi.ToString(f, ci)}";
                    lo = hi;
                }
            }
            return r;
        }

        // ---------- layer state ----------
        private static Layer OneLayer(Map map, string name)
        {
            var m = map.GetLayersAsFlattenedList().Where(l => Eq(l.Name, name)).ToList();
            if (m.Count == 0) throw new Exception($"layer not found in map {map.Name}: {name}");
            if (m.Count > 1) throw new Exception($"{m.Count} layers in map {map.Name} are named {name}; rename one first");
            return m[0];
        }

        private static List<Layer> Siblings(Map map, Layer l) => (l.Parent ?? map).Layers.ToList();

        private static object DoSetLayerProperties(JsonElement root)
        {
            var map = PickMap(root); string mapName = map.Name;
            var layer = OneLayer(map, Str(root, "layer") ?? throw new Exception("missing 'layer'")); string name = layer.Name;
            bool? visible = Bool(root, "visible"); double? tr = Num(root, "transparency"); string move = Str(root, "position")?.ToLowerInvariant();
            if (visible == null && tr == null && move == null) throw new Exception("give visible, transparency or position");
            if (tr < 0 || tr > 100) throw new Exception("transparency must be 0 (opaque) to 100");
            Map Again() => Project.Current.GetItems<MapProjectItem>().FirstOrDefault(m => Eq(m.Name, mapName))?.GetMap() ?? throw new Exception("map not found: " + mapName);

            int target = -1, from = -1; var parent = (layer.Parent ?? map) as ILayerContainerEdit;
            if (move != null)
            {
                if (parent == null) throw new Exception($"{name} cannot be moved inside its group");
                var sib = Siblings(map, layer); from = sib.IndexOf(layer);
                var rest = sib.Where(l => l != layer).ToList();
                if (move == "top") target = 0;
                else if (move == "bottom") target = rest.Count;
                else if (move == "above" || move == "below")
                {
                    var other = OneLayer(map, Str(root, "reference_layer") ?? throw new Exception("position=above|below needs reference_layer"));
                    int i = rest.IndexOf(other);
                    if (i < 0) throw new Exception($"{name} and {other.Name} are not in the same group");
                    target = move == "above" ? i : i + 1;
                }
                else throw new Exception("position must be top|bottom|above|below");
            }
            bool wasVisible = layer.IsVisible; double wasTr = layer.Transparency;
            if (visible.HasValue || tr.HasValue)
            {
                Remember(new Backup { Kind = "layer state", Name = name, Map = mapName, Note = "set_layer_properties",
                    Undo = () => { var l = OneLayer(Again(), name); l.SetVisibility(wasVisible); l.SetTransparency(wasTr); } });
                if (visible.HasValue) layer.SetVisibility(visible.Value);
                if (tr.HasValue) layer.SetTransparency(tr.Value);
            }
            if (move != null && target != from)
            {
                Remember(new Backup { Kind = "layer order", Name = name, Map = mapName, Note = "set_layer_properties",
                    Undo = () => { var m = Again(); var l = OneLayer(m, name); ((ILayerContainerEdit)(l.Parent ?? m)).MoveLayer(l, from); } });
                parent.MoveLayer(layer, target);
            }
            string hidden = null;
            for (var p = layer.Parent as Layer; p != null; p = p.Parent as Layer) if (!p.IsVisible) hidden = p.Name;
            return new { map = mapName, layer = name, visible = layer.IsVisible, hiddenByGroup = layer.IsVisible ? hidden : null, transparency = layer.Transparency, order = Siblings(map, layer).Select(l => l.Name).ToList() };
        }

        // ---------- layout styles ----------
        private static string StyleDir => Path.Combine(BaseDir, "arcgis-styles");
        private static string StyleFile(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new Exception("missing 'style'");
            if (name.Length > 80 || name.StartsWith('.') || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new Exception("style name cannot be used as a file name: " + name);
            return Path.Combine(StyleDir, name + ".json");
        }

        private static object DoLayoutStyle(JsonElement root)
        {
            switch ((Str(root, "action") ?? "").ToLowerInvariant())
            {
                case "list":
                    return new { styles = Directory.Exists(StyleDir) ? Directory.GetFiles(StyleDir, "*.json").Select(f => new { name = Path.GetFileNameWithoutExtension(f), saved = File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm") }).ToArray() : null, folder = StyleDir };
                case "save": return SaveStyle(root);
                case "apply": return ApplyStyle(root);
                default: throw new Exception("action must be list|save|apply");
            }
        }

        private static object SaveStyle(JsonElement root)
        {
            var layout = PickLayout(root); string file = StyleFile(Str(root, "style"));
            if (File.Exists(file) && Bool(root, "overwrite") != true) throw new Exception("this style exists already; ask the user, then pass overwrite=true");
            var pg = layout.GetPage(); var els = new JsonArray();
            foreach (var e in layout.GetElementsAsFlattenedList())
            {
                var b = Bounds(e);
                els.Add(new JsonObject { ["name"] = e.Name, ["kind"] = KindOf(e), ["box"] = new JsonArray(b.XMin, b.YMin, b.Width, b.Height), ["cim"] = JsonNode.Parse(e.GetDefinition().ToJson()) });
            }
            Directory.CreateDirectory(StyleDir);
            File.WriteAllText(file, new JsonObject { ["format"] = 1, ["from"] = layout.Name, ["pageWidth"] = pg.Width, ["pageHeight"] = pg.Height, ["units"] = pg.Units?.Name, ["elements"] = els }.ToJsonString());
            return new { saved = Path.GetFileNameWithoutExtension(file), file, elements = els.Count };
        }

        private static object ApplyStyle(JsonElement root)
        {
            var layout = PickLayout(root); string file = StyleFile(Str(root, "style"));
            if (!File.Exists(file)) throw new Exception("style not found: " + Str(root, "style"));
            var what = Strings(root, "what"); if (what.Count == 0) what = new List<string> { "position", "text", "surrounds", "grid" };
            var bad = what.Except(new[] { "position", "text", "surrounds", "grid" }).ToList();
            if (bad.Count > 0) throw new Exception("what may hold position, text, surrounds, grid; not " + string.Join(", ", bad));
            var style = JsonNode.Parse(File.ReadAllText(file)); var pg = layout.GetPage(); string note = null;
            if (what.Contains("position") && (Math.Abs((double)style["pageWidth"] - pg.Width) > pg.Width * 0.01 || Math.Abs((double)style["pageHeight"] - pg.Height) > pg.Height * 0.01 || (string)style["units"] != pg.Units?.Name))
            { what.Remove("position"); note = $"positions skipped: the style was saved from a {style["pageWidth"]} x {style["pageHeight"]} {style["units"]} page"; }

            var all = layout.GetElementsAsFlattenedList().ToList(); var src = style["elements"].AsArray().Select(n => n.AsObject()).ToList();
            var done = new List<string>(); var missing = new List<string>(); var used = new HashSet<Element>();
            Element Match(JsonObject s)
            {   // by name; else the only element of its kind on both sides
                string n = (string)s["name"], k = (string)s["kind"];
                var same = all.Where(e => KindOf(e) == k).ToList(); var named = same.Where(e => Eq(e.Name, n)).ToList();
                if (named.Count == 1) return named[0];
                return named.Count == 0 && k != "group" && same.Count == 1 && src.Count(x => (string)x["kind"] == k) == 1 ? same[0] : null;
            }
            foreach (var s in src)
            {
                string kind = (string)s["kind"]; var el = Match(s);
                if (el == null || !used.Add(el)) { missing.Add((string)s["name"]); continue; }
                if (kind == "group") continue;   // its members are handled one by one
                var from = CIMObject.FromJson(s["cim"].ToJsonString()) as CIMElement; var def = el.GetDefinition(); var did = new List<string>();
                string backup = def.ToJson();
                if (what.Contains("text") && def is CIMGraphicElement tg && from is CIMGraphicElement sg && TextSym(tg.Graphic) != null && TextSym(sg.Graphic) != null)
                {
                    var sym = TextSym(sg.Graphic).MakeSymbolReference();
                    if (tg.Graphic is CIMTextGraphic a) a.Symbol = sym; else ((CIMParagraphTextGraphic)tg.Graphic).Symbol = sym;
                    did.Add("text");
                }
                if (what.Contains("surrounds") && def is CIMMapSurround ts && from is CIMMapSurround ss)
                {
                    if (def is CIMLegend tl && from is CIMLegend sl) CopyLegendLook(sl, tl);
                    else
                    {   // everything about the look; name, place and map frame stay those of this layout
                        ss.Name = ts.Name; ss.MapFrame = ts.MapFrame; ss.Frame = ts.Frame; ss.Anchor = ts.Anchor; ss.Rotation = ts.Rotation; ss.RotationCenter = ts.RotationCenter;
                        ss.Locked = ts.Locked; ss.Visible = ts.Visible; ss.CustomProperties = ts.CustomProperties;
                        def = ss;
                    }
                    did.Add("surrounds");
                }
                if (what.Contains("grid") && def is CIMMapFrame tm && from is CIMMapFrame sm) { tm.Grids = sm.Grids; tm.GraphicFrame = sm.GraphicFrame; did.Add("grid"); }
                bool place = what.Contains("position");
                if (did.Count == 0 && !place) continue;
                Remember(new Backup { Kind = "element", Name = el.Name, Layout = layout.Name, Json = backup, Note = "layout_style" });
                if (did.Count > 0) el.SetDefinition(def);
                if (place)
                {
                    var b = s["box"].AsArray().Select(x => (double)x).ToArray(); bool pointText = def is CIMGraphicElement g && g.Graphic is CIMTextGraphic;
                    if (!pointText && b[2] > 0 && b[3] > 0)
                    {
                        bool keep = el.GetLockedAspectRatio(); if (keep) el.SetLockedAspectRatio(false);
                        el.SetWidth(b[2]); el.SetHeight(b[3]); if (keep) el.SetLockedAspectRatio(true);
                    }
                    // Texts differ in length: keep a centered or right-aligned title centered or right-aligned.
                    double room = pointText ? b[2] - Bounds(el).Width : 0;
                    var ha = pointText ? TextSym(((CIMGraphicElement)def).Graphic)?.HorizontalAlignment : null;
                    MoveLowerLeftTo(el, b[0] + (ha == HorizontalAlignment.Center ? room / 2 : ha == HorizontalAlignment.Right ? room : 0), b[1]);
                    did.Add("position");
                }
                done.Add($"{el.Name} ({string.Join(", ", did)})");
            }
            if (done.Count == 0) throw new Exception("nothing in this layout matches the style");
            return new { layout = layout.Name, style = Str(root, "style"), applied = done, notInThisLayout = missing, untouched = all.Where(e => !used.Contains(e)).Select(e => e.Name).ToList(), note };
        }

        private static void CopyLegendLook(CIMLegend s, CIMLegend t)
        {
            t.GraphicFrame = s.GraphicFrame; t.TitleSymbol = s.TitleSymbol; t.ShowTitle = s.ShowTitle; t.AutoFonts = s.AutoFonts; t.MinFontSize = s.MinFontSize;
            t.DefaultPatchWidth = s.DefaultPatchWidth; t.DefaultPatchHeight = s.DefaultPatchHeight; t.FittingStrategy = s.FittingStrategy; t.Columns = s.Columns; t.ScaleSymbols = s.ScaleSymbols;
            t.GroupGap = s.GroupGap; t.HeadingGap = s.HeadingGap; t.HorizontalItemGap = s.HorizontalItemGap; t.PatchGap = s.PatchGap; t.TextGap = s.TextGap; t.TitleGap = s.TitleGap;
            t.ItemGap = s.ItemGap; t.ClassGap = s.ClassGap; t.LayerNameGap = s.LayerNameGap;
            if (s.DefaultLegendItem != null) t.DefaultLegendItem = s.DefaultLegendItem;
            foreach (var i in t.Items ?? Array.Empty<CIMLegendItem>())
            {   // the same layer if the style has it, else the style's first item
                var m = s.Items?.FirstOrDefault(x => Eq(x.Name, i.Name)) ?? s.Items?.FirstOrDefault(); if (m == null) break;
                i.LayerNameSymbol = m.LayerNameSymbol; i.HeadingSymbol = m.HeadingSymbol; i.LabelSymbol = m.LabelSymbol; i.DescriptionSymbol = m.DescriptionSymbol; i.GroupLayerNameSymbol = m.GroupLayerNameSymbol;
                i.PatchWidth = m.PatchWidth; i.PatchHeight = m.PatchHeight; i.ClassIndent = m.ClassIndent; i.HeadingIndent = m.HeadingIndent; i.LayerNameIndent = m.LayerNameIndent;
                i.ShowLayerName = m.ShowLayerName; i.ShowHeading = m.ShowHeading; i.ShowGroupLayerName = m.ShowGroupLayerName;
            }
        }
    }
}
