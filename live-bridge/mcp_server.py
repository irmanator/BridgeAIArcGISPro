"""MCP server bridging an AI client to the LIVE ArcGIS Pro session.

Modified from Jasper0122/CLI-Anything-Arcgis-Pro v0.1.0 (Apache-2.0). See CHANGES.md.

Architecture:
    MCP client  --stdio JSON-RPC-->  this server  --HTTP-->  BridgeAIArcGISPro
    add-in (inside ArcGIS Pro, 127.0.0.1:4004)  -->  live project (QueuedTask).

Zero third-party deps: implements the MCP stdio protocol by hand using only the
standard library, so it runs on any Python 3 without `pip install`.
"""

import sys
import json
import urllib.request
import urllib.error
import os

# BRIDGE_AI_HOME must match the one ArcGIS Pro was started with; only needed for a second, separate Pro.
BASE_DIR = os.environ.get("BRIDGE_AI_HOME") or os.path.join(os.path.expanduser("~"), ".cli-anything")
TOKEN_PATH = os.path.join(BASE_DIR, "arcgis-bridge.token")
SETTINGS_PATH = os.path.join(BASE_DIR, "arcgis-bridge.json")  # written by the add-in's ribbon


def bridge_url():
    """Read on every call, so a port change in the ribbon needs no client restart."""
    port = 4004
    try:
        with open(SETTINGS_PATH, encoding="utf-8") as f:
            port = int(json.load(f)["port"])
    except (OSError, ValueError, KeyError, TypeError):
        pass
    return f"http://127.0.0.1:{port}/"


def _token():
    try:
        with open(TOKEN_PATH, encoding="utf-8") as f:
            return f.read().strip()
    except OSError:
        return ""


def log(msg):
    print(f"[arcgis-mcp] {msg}", file=sys.stderr, flush=True)


def call_bridge(payload, timeout=180):
    """POST a command to the in-Pro bridge and return its parsed JSON."""
    data = json.dumps(payload).encode("utf-8")
    url = bridge_url()
    req = urllib.request.Request(
        url, data=data, headers={"Content-Type": "application/json", "X-Bridge-Token": _token()}
    )
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        return {"ok": False, "error": f"bridge refused the request (HTTP {e.code}). Token file: {TOKEN_PATH}"}
    except urllib.error.URLError as e:
        return {
            "ok": False,
            "error": (
                f"cannot reach ArcGIS Pro at {url}: {e.reason}. "
                "Open ArcGIS Pro with a project and check that the AI Bridge tab shows Connected."
            ),
        }
    except Exception as e:  # noqa: BLE001
        return {"ok": False, "error": f"bridge call failed: {e}"}


def _tool(name, desc, props, req=()):
    return {"name": name, "description": desc, "inputSchema": {"type": "object", "properties": props, "required": list(req)}}

_S = {"type": "string"}; _N = {"type": "number"}
_LAYOUT = {"type": "string", "description": "Layout name (default: active/first layout)."}
_B = {"type": "boolean"}; _I = {"type": "integer"}
_MAP = {"type": "string", "description": "Map name (default: active map, else the first one)."}
_LAYOUTS = {"type": "array", "items": {"type": "string"}, "description": "Instead of layout: apply the same change to these layouts, or [\"*\"] for all. Undone as one step. Layouts where it fails are reported and left unchanged."}
_WHERE = {"layout": _LAYOUT, "layouts": _LAYOUTS}
_PLACE = {"place": {"type": "string", "enum": ["top-left", "top-center", "top-right", "center-left", "center", "center-right", "bottom-left", "bottom-center", "bottom-right"], "description": "Position inside the page, or inside relative_to."},
          "relative_to": {"type": "string", "description": "Element name, e.g. the map frame (default: the page)."},
          "margin": {"type": "number", "description": "Distance from the edge in page units (default 10 mm)."}, "x": _N, "y": _N}
_FONT = {"font_size": {"type": "number", "description": "Points."}, "font_family": _S, "font_style": {"type": "string", "description": "Regular, Bold, Italic, Bold Italic"}}
_DASH = {"type": "string", "enum": ["solid", "dotted", "dashed"]}
_HEX = {"type": "string", "description": "Hex color, e.g. #FF0000"}
_NAMES = {"type": "array", "items": {"type": "string"}, "description": "Element names from arcgis_list_elements."}
_COLORS = {"type": "array", "items": {"type": "string"}}
_WAIT = {"type": "number", "description": "Seconds to wait before answering (default 45, maximum 120)."}

CORE_TOOLS = [
    _tool("arcgis_ping", "State of the open ArcGIS Pro project: name, maps, layouts, active map/layout. Call this first.", {}),
    _tool("arcgis_export_layout", "Export a layout of the open project to PDF. Returns path and size.", {
        "out": {"type": "string", "description": r"Absolute PDF path, e.g. C:\temp\map.pdf"},
        "layout": _LAYOUT, "dpi": {"type": "integer", "description": "Resolution (default 300)."}}, ["out"]),
    _tool("arcgis_zoom_to", "Open the map tab that holds a feature layer and zoom to it. With 'where', select the matching features and zoom to them. Layouts are not affected.", {
        "layer": _S, "where": {"type": "string", "description": "Optional SQL, e.g. \"POP > 1000\"."}, "map": _MAP}, ["layer"]),
    _tool("arcgis_query", "Read attribute rows (no geometry) of a feature layer.", {
        "layer": _S, "where": {"type": "string", "description": "Optional SQL where clause."}, "map": _MAP,
        "limit": {"type": "integer", "description": "Maximum rows (default 50, 0 = no limit)."}}, ["layer"]),
    _tool("arcgis_list_layers", "List layers of a map in drawing order with visibility, transparency, renderer, symbol layers or classes (value, label, color). Use before changing colors.", {"map": _MAP}),
    _tool("arcgis_set_layer_color", "Change color, width or dash of a feature layer drawn with one symbol, keeping the rest of the symbol. For colors per value or class use arcgis_set_renderer.", {
        "layer": _S, "color": {"type": "string", "description": "Hex, e.g. #FF0000"},
        "target": {"type": "string", "enum": ["stroke", "fill", "both"], "description": "Default: stroke."},
        "width": {"type": "number", "description": "Points."},
        "dash": {"type": "string", "enum": ["solid", "dotted", "dashed"]},
        "symbol_layer_index": _I, "map": _MAP}, ["layer", "color"]),
    _tool("arcgis_set_renderer", "Choose how a feature layer is drawn. unique: one color per value of field (colors/labels override single values; without field, recolors the existing classes and keeps the rest). graduated: numeric field in classes colored along ramp (low to high), classified by method or by breaks; without field, recolors the existing classes. single: one color.", {
        "layer": _S, "map": _MAP, "type": {"type": "string", "enum": ["unique", "graduated", "single"]}, "field": {"type": "string", "description": "Field name or alias."},
        "colors": {"type": "object", "additionalProperties": {"type": "string"}, "description": "unique: value -> hex, e.g. {\"Arteri\": \"#FF0000\"}"}, "labels": {"type": "object", "additionalProperties": {"type": "string"}, "description": "unique: value -> legend text"},
        "palette": {**_COLORS, "description": "unique: hex colors to use in turn (default: a color-blind safe palette)."}, "show_others": {"type": "boolean", "description": "unique: draw values outside the list."},
        "classes": {"type": "integer", "description": "graduated: number of classes (default 5)."}, "method": {"type": "string", "enum": ["natural", "quantile", "equal"]},
        "breaks": {"type": "array", "items": {"type": "number"}, "description": "graduated: upper bound of each class, increasing. Features above the last one are not drawn."},
        "ramp": {**_COLORS, "description": "graduated: 2 or more hex colors from low to high."}, "decimals": {"type": "integer", "description": "graduated: decimals in the legend labels."},
        "color": {"type": "string", "description": "single: hex color."}, "width": {"type": "number", "description": "Points: line width, polygon outline width or point size."}, "outline_color": {"type": "string", "description": "Polygon outline (hex)."}}, ["layer", "type"]),
    _tool("arcgis_set_layer_properties", "Show or hide a layer, set its transparency, or move it in the drawing order.", {
        "layer": _S, "map": _MAP, "visible": _B, "transparency": {"type": "number", "description": "0 = opaque, 100 = invisible."},
        "position": {"type": "string", "enum": ["top", "bottom", "above", "below"], "description": "Within its group; above/below need reference_layer."}, "reference_layer": _S}, ["layer"]),
    _tool("arcgis_run_gp", "Run a geoprocessing tool, e.g. tool='analysis.Buffer', params=['C:/d.gdb/roads','C:/d.gdb/roads_buf','100 Meters']. Outputs are added to the map. NOT covered by undo_last. If the result says running=true, follow it with arcgis_gp_status; do not start it again. Existing outputs are kept unless overwrite=true; delete/truncate tools need allow_destructive=true. Set either one only after the user agreed.", {
        "tool": {"type": "string", "description": "toolbox.Tool, e.g. analysis.Buffer, management.Dissolve, sa.Slope"},
        "params": {"type": "array", "items": {"type": "string"}, "description": "Positional parameters in the tool's order. Use full dataset paths; layer names are unreliable here."},
        "overwrite": _B, "allow_destructive": _B, "wait_seconds": _WAIT}, ["tool", "params"]),
    _tool("arcgis_gp_status", "Follow a geoprocessing job that arcgis_run_gp reported as still running: returns its result once finished. cancel=true stops it. Without job_id, lists the jobs of this Pro session.", {
        "job_id": _I, "cancel": _B, "wait_seconds": _WAIT}),
    _tool("arcgis_open_map", "Open a map in a view tab.", {"map": _MAP}),
]

LAYOUT_TOOLS = [
    _tool("arcgis_list_layouts", "List layouts of the OPEN Pro project with page size/units. Layout coordinates: origin = lower-left of the page, in page units (usually mm).", {}),
    _tool("arcgis_list_elements", "List all elements of a layout from back to front (name, type, box x/y/width/height from lower-left, text, font size, map frame scale). Call this first to find element names before editing.", {"layout": _LAYOUT}),
    _tool("arcgis_move_element", "Move a layout element: place (with margin, relative_to), or x,y of its lower-left corner, or relative dx,dy. Page units from the lower-left of the page.", {
        **_WHERE, "element": _S, **_PLACE, "dx": _N, "dy": _N}, ["element"]),
    _tool("arcgis_resize_element", "Resize a layout element (lower-left corner stays fixed): width and/or height in page units, or scale_pct.", {**_WHERE, "element": _S, "width": _N, "height": _N, "scale_pct": _N}, ["element"]),
    _tool("arcgis_set_text_style", "Edit a text element in a layout: text, font_size (pt) or font_size_delta (e.g. -1), font_family, font_style (Regular/Bold/Italic), color (hex).", {**_WHERE, "element": _S, "text": _S, "font_size": _N, "font_size_delta": _N, "font_family": _S, "font_style": _S, "color": _S}, ["element"]),
    _tool("arcgis_set_layer_labels", "Label settings of a feature layer in the map: show (true/false), font_size or font_size_delta (pt), font_family, font_style, color (hex), optional label_class. Applies to all label classes unless label_class is given.", {"layer": _S, "map": _S, "show": {"type": "boolean"}, "label_class": _S, "font_size": _N, "font_size_delta": _N, "font_family": _S, "font_style": _S, "color": _S}, ["layer"]),
    _tool("arcgis_add_element", "Add an element to a layout. Needs type and a position (place, or x and y; a line needs x, y, x2, y2). text: text, font, align; a width makes it wrap. legend: text = title, lists the visible layers of the map frame. scale_bar: units, division, divisions, style. north_arrow: style. rectangle: color (outline). fill_color: inside of a rectangle, or background of other framed elements. picture: path. map_frame: map.", {
        **_WHERE, "type": {"type": "string", "enum": ["text", "legend", "scale_bar", "north_arrow", "line", "rectangle", "picture", "map_frame"]},
        "name": {"type": "string", "description": "Name for the new element (default: Text, Legend, Scale Bar, ...)."}, **_PLACE, "width": _N, "height": _N, "x2": _N, "y2": _N,
        "text": _S, **_FONT, "align": {"type": "string", "enum": ["left", "center", "right"]}, "color": _HEX, "fill_color": _HEX, "line_width": {"type": "number", "description": "Points."}, "dash": _DASH,
        "map_frame": {"type": "string", "description": "Map frame the legend, scale bar or north arrow belongs to (default: the largest)."},
        "style": {"type": "string", "description": "Style name from ArcGIS Pro, e.g. 'Scale Line 1 Metric' or 'ArcGIS North 6'. A wrong name returns the available ones."},
        "units": {"type": "string", "enum": ["km", "m", "mi"]}, "division": {"type": "number", "description": "Length of one division in units; the bar width follows."}, "divisions": _I,
        "path": {"type": "string", "description": "Absolute path of a picture file on this computer."}, "map": {"type": "string", "description": "Map to show, for type=map_frame."}}, ["type"]),
    _tool("arcgis_delete_elements", "Delete layout elements by name. Locked elements are refused. Can be undone with arcgis_undo_last.", {**_WHERE, "elements": _NAMES}, ["elements"]),
    _tool("arcgis_set_element", "Rename (new_name), lock/unlock, show/hide a layout element, or bring it to the front/back.", {
        **_WHERE, "element": _S, "new_name": _S, "locked": _B, "visible": _B, "order": {"type": "string", "enum": ["front", "back"]}}, ["element"]),
    _tool("arcgis_arrange_elements", "Align several elements and/or space them evenly. align: to the outer edge of the group, or to relative_to ('page' or an element). distribute: equal gaps between the outermost elements, or a fixed gap from the first one.", {
        **_WHERE, "elements": _NAMES, "align": {"type": "string", "enum": ["left", "right", "top", "bottom", "center-x", "center-y"]}, "relative_to": _S,
        "distribute": {"type": "string", "enum": ["horizontal", "vertical"]}, "gap": {"type": "number", "description": "Page units."}}, ["elements"]),
    _tool("arcgis_set_grid", "Add or change the latitude/longitude grid of a map frame. Adds one when there is none, with an interval that suits the map unless given. Only the given settings change. label_format: dms = 8°30'0\"S, dm = 8°30'S, dd = 8.5°S.", {
        **_WHERE, "map_frame": {"type": "string", "description": "Default: the largest map frame."}, "interval_minutes": {"type": "number", "description": "30 = half a degree, 60 = one degree."},
        "label_format": {"type": "string", "enum": ["dms", "dm", "dd"]}, **_FONT, "color": {"type": "string", "description": "Label color (hex)."}, "label_offset": {"type": "number", "description": "Distance of the labels from the frame, points."},
        "line_color": _HEX, "line_width": {"type": "number", "description": "Points."}, "dash": _DASH, "remove": {"type": "boolean", "description": "Remove all grids of this map frame."}}),
    _tool("arcgis_layout_style", "Reuse the look of one layout on others. save: store layout's element positions, text styles, legend/scale bar/north arrow looks and grid under a name. apply: use it on layout or layouts; elements match by name, or by kind when there is only one. Texts and legend contents stay. list: stored styles.", {
        "action": {"type": "string", "enum": ["list", "save", "apply"]}, "style": {"type": "string", "description": "Style name, e.g. 'A3 standar'."}, **_WHERE,
        "what": {"type": "array", "items": {"type": "string", "enum": ["position", "text", "surrounds", "grid"]}, "description": "Parts to apply (default: all)."},
        "overwrite": {"type": "boolean", "description": "Replace a saved style of the same name, after the user agreed."}}, ["action"]),
    _tool("arcgis_get_definition", "Read the raw CIM JSON definition of a layer, layout or layout element (kind=layer|layout|element, name). Use it to inspect anything the specific tools do not cover; edit the JSON and send it back with arcgis_set_definition.", {"kind": {"type": "string", "enum": ["layer", "layout", "element"]}, "name": _S, "layout": _LAYOUT, "map": _S, "max_chars": {"type": "integer"}}, ["kind"]),
    _tool("arcgis_set_definition", "Write a modified CIM JSON definition back (same kind/name as get_definition; send the FULL json). Use it only for what the specific tools do not cover.", {"kind": {"type": "string", "enum": ["layer", "layout", "element"]}, "name": _S, "layout": _LAYOUT, "map": _S, "json": _S, "json_file": {"type": "string", "description": "JSON file inside the .cli-anything folder of the user profile, instead of json. Bundled: arcgis-templates/graticule_30min.json (use with merge=true on a map frame)."}, "merge": {"type": "boolean", "description": "true = the JSON is a patch: its top-level keys replace those of the current definition (e.g. {\"grids\": [...]} on a map frame)."}}, ["kind"]),
    _tool("arcgis_undo_last", "Undo the most recent command made through this toolkit, including everything it changed on several layouts. Lasts for the current Pro session; separate from Pro's Ctrl+Z. Saved files and geoprocessing are not undone.", {}),
    _tool("arcgis_open_layout", "Open a layout in a view tab so the user can watch edits.", {"layout": _LAYOUT}),
    _tool("arcgis_save_project", "Save the open ArcGIS Pro project. Only when the user asks.", {}),
]

TOOLS = CORE_TOOLS + LAYOUT_TOOLS
COMMANDS = {t["name"]: t["name"][len("arcgis_"):] for t in TOOLS}  # arcgis_ping -> ping

INSTRUCTIONS = (  # some clients only read the first 512 characters
    "Edits the project open in ArcGIS Pro, live. Start with arcgis_ping, then list layouts, elements or layers and use their exact names. "
    "Every edit except geoprocessing can be undone with arcgis_undo_last. Nothing is saved until arcgis_save_project; call that only when asked. "
    "Geoprocessing needs full dataset paths; if it says running=true, follow it with arcgis_gp_status and do not start it again."
)


def handle(req):
    method = req.get("method")
    rid = req.get("id")

    if method == "initialize":
        client_ver = (req.get("params") or {}).get("protocolVersion", "2024-11-05")
        return ok(rid, {
            "protocolVersion": client_ver,
            "capabilities": {"tools": {}},
            "instructions": INSTRUCTIONS,
            "serverInfo": {"name": "BridgeAIArcGISPro", "version": "0.4.0"},
        })

    if method in ("notifications/initialized", "initialized"):
        return None  # notification, no response

    if method == "ping":
        return ok(rid, {})

    if method == "tools/list":
        return ok(rid, {"tools": TOOLS})

    if method == "tools/call":
        params = req.get("params") or {}
        name = params.get("name")
        args = params.get("arguments") or {}
        cmd = COMMANDS.get(name)
        if cmd is None:
            return err(rid, -32601, f"unknown tool: {name}")
        payload = dict(args)
        payload["command"] = cmd  # set last: arguments must not override it
        result = call_bridge(payload)
        data = result.get("data")
        failed = isinstance(data, dict) and data.get("succeeded") is False  # a failed GP tool is an error
        text = json.dumps(result, ensure_ascii=False, indent=2)
        return ok(rid, {
            "content": [{"type": "text", "text": text}],
            "isError": not result.get("ok", False) or failed,
        })

    if rid is not None:
        return err(rid, -32601, f"method not found: {method}")
    return None


def ok(rid, result):
    return {"jsonrpc": "2.0", "id": rid, "result": result}


def err(rid, code, message):
    return {"jsonrpc": "2.0", "id": rid, "error": {"code": code, "message": message}}


# BOM / zero-width codepoints some pipes prepend to the first line.
_BOM_CODEPOINTS = (0xFEFF, 0xFFFE, 0x200B)


def main():
    # MCP clients speak UTF-8 over stdio. On a non-UTF-8 locale (e.g. Chinese GBK)
    # Python would otherwise mis-decode the stream — force UTF-8 both ways.
    try:
        sys.stdin.reconfigure(encoding="utf-8")
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    log(f"started, bridging to {bridge_url()}")
    for raw in sys.stdin:
        line = raw.strip()
        while line and ord(line[0]) in _BOM_CODEPOINTS:
            line = line[1:]
        if not line:
            continue
        try:
            req = json.loads(line)
        except Exception as e:  # noqa: BLE001
            log(f"bad json: {e}")
            continue
        try:
            resp = handle(req)
        except Exception as e:  # noqa: BLE001
            rid = req.get("id")
            resp = err(rid, -32603, str(e)) if rid is not None else None
        if resp is not None:
            sys.stdout.write(json.dumps(resp) + "\n")
            sys.stdout.flush()


if __name__ == "__main__":
    main()
