"""MCP server bridging an AI client to the LIVE ArcGIS Pro session.

Modified from Jasper0122/CLI-Anything-Arcgis-Pro v0.1.0 (Apache-2.0). See CHANGES.md.

Architecture:
    MCP client  --stdio JSON-RPC-->  this server  --HTTP-->  ProSimpleMapExport
    add-in (inside ArcGIS Pro, 127.0.0.1:5005)  -->  live project (QueuedTask).

Zero third-party deps: implements the MCP stdio protocol by hand using only the
standard library, so it runs on any Python 3 without `pip install`.
"""

import sys
import json
import urllib.request
import urllib.error
import os

BASE_DIR = os.path.join(os.path.expanduser("~"), ".cli-anything")
TOKEN_PATH = os.path.join(BASE_DIR, "arcgis-bridge.token")
SETTINGS_PATH = os.path.join(BASE_DIR, "arcgis-bridge.json")  # written by the add-in's ribbon


def bridge_url():
    """Read on every call, so a port change in the ribbon needs no client restart."""
    port = 5005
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
    _tool("arcgis_list_layers", "List layers of a map with renderer type and symbol layers (index, type, color, width). Use before arcgis_set_layer_color.", {"map": _MAP}),
    _tool("arcgis_set_layer_color", "Change color, width or dash of a feature layer that uses a single-symbol renderer. Backed up (undo_last).", {
        "layer": _S, "color": {"type": "string", "description": "Hex, e.g. #FF0000"},
        "target": {"type": "string", "enum": ["stroke", "fill", "both"], "description": "Default: stroke."},
        "width": {"type": "number", "description": "Points."},
        "dash": {"type": "string", "enum": ["solid", "dotted", "dashed"]},
        "symbol_layer_index": _I, "map": _MAP}, ["layer", "color"]),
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
    _tool("arcgis_list_elements", "List all elements of a layout (name, type, box x/y/width/height from lower-left, text, font size, map frame scale). Call this first to find element names before editing.", {"layout": _LAYOUT}),
    _tool("arcgis_move_element", "Move a layout element. Either absolute x,y of its lower-left corner, relative dx,dy, or place=bottom-left|bottom-right|top-left|top-right|center|bottom-center|top-center inside the page (or inside relative_to=<element name>) with margin (page units, default 10). Backed up automatically (undo_last).", {"layout": _LAYOUT, "element": _S, "place": {"type": "string", "enum": ["bottom-left", "bottom-right", "top-left", "top-right", "center", "bottom-center", "top-center"]}, "relative_to": _S, "margin": _N, "x": _N, "y": _N, "dx": _N, "dy": _N}, ["element"]),
    _tool("arcgis_resize_element", "Resize a layout element (lower-left corner stays fixed): width and/or height in page units, or scale_pct. Backed up (undo_last).", {"layout": _LAYOUT, "element": _S, "width": _N, "height": _N, "scale_pct": _N}, ["element"]),
    _tool("arcgis_set_text_style", "Edit a text element in a layout: text, font_size (pt) or font_size_delta (e.g. -1), font_family, font_style (Regular/Bold/Italic), color (hex). Backed up (undo_last).", {"layout": _LAYOUT, "element": _S, "text": _S, "font_size": _N, "font_size_delta": _N, "font_family": _S, "font_style": _S, "color": _S}, ["element"]),
    _tool("arcgis_set_layer_labels", "Label settings of a feature layer in the map: show (true/false), font_size or font_size_delta (pt), font_family, font_style, color (hex), optional label_class. Applies to all label classes unless label_class is given. Backed up (undo_last).", {"layer": _S, "map": _S, "show": {"type": "boolean"}, "label_class": _S, "font_size": _N, "font_size_delta": _N, "font_family": _S, "font_style": _S, "color": _S}, ["layer"]),
    _tool("arcgis_get_definition", "Read the raw CIM JSON definition of a layer, layout or layout element (kind=layer|layout|element, name). Use it to inspect anything the specific tools do not cover; edit the JSON and send it back with arcgis_set_definition.", {"kind": {"type": "string", "enum": ["layer", "layout", "element"]}, "name": _S, "layout": _LAYOUT, "map": _S, "max_chars": {"type": "integer"}}, ["kind"]),
    _tool("arcgis_set_definition", "Write a modified CIM JSON definition back (same kind/name as get_definition; send the FULL json). Backed up automatically (undo_last). Prefer small targeted edits.", {"kind": {"type": "string", "enum": ["layer", "layout", "element"]}, "name": _S, "layout": _LAYOUT, "map": _S, "json": _S, "json_file": {"type": "string", "description": "JSON file inside the .cli-anything folder of the user profile, instead of json. Bundled: arcgis-templates/graticule_30min.json (use with merge=true on a map frame)."}, "merge": {"type": "boolean", "description": "true = the JSON is a patch: its top-level keys replace those of the current definition (e.g. {\"grids\": [...]} on a map frame)."}}, ["kind"]),
    _tool("arcgis_undo_last", "Undo the most recent change made through this toolkit (restores the saved previous definition). The undo stack lasts for the current Pro session and is separate from Pro's Ctrl+Z.", {}),
    _tool("arcgis_open_layout", "Open a layout in a view tab so the user can watch edits.", {"layout": _LAYOUT}),
    _tool("arcgis_save_project", "Save the open ArcGIS Pro project. Only when the user asks.", {}),
]

TOOLS = CORE_TOOLS + LAYOUT_TOOLS


def handle(req):
    method = req.get("method")
    rid = req.get("id")

    if method == "initialize":
        client_ver = (req.get("params") or {}).get("protocolVersion", "2024-11-05")
        return ok(rid, {
            "protocolVersion": client_ver,
            "capabilities": {"tools": {}},
            "serverInfo": {"name": "arcgis-pro-bridge", "version": "0.2.2"},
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
        command_map = {
            "arcgis_ping": "ping",
            "arcgis_export_layout": "export_layout",
            "arcgis_zoom_to": "zoom_to",
            "arcgis_query": "query",
            "arcgis_run_gp": "run_gp",
            "arcgis_gp_status": "gp_status",
            "arcgis_open_map": "open_map",
            "arcgis_list_layers": "list_layers",
            "arcgis_set_layer_color": "set_layer_color",
            "arcgis_list_layouts": "list_layouts",
            "arcgis_list_elements": "list_elements",
            "arcgis_move_element": "move_element",
            "arcgis_resize_element": "resize_element",
            "arcgis_set_text_style": "set_text_style",
            "arcgis_set_layer_labels": "set_layer_labels",
            "arcgis_get_definition": "get_definition",
            "arcgis_set_definition": "set_definition",
            "arcgis_undo_last": "undo_last",
            "arcgis_open_layout": "open_layout",
            "arcgis_save_project": "save_project",
        }
        cmd = command_map.get(name)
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
