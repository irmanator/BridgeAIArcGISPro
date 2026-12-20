# Changes from upstream

Based on Jasper0122/CLI-Anything-Arcgis-Pro v0.1.0 (commit `26a7d3e`, Apache-2.0).
Upstream moved to PolyForm Noncommercial in commit `042ea61`; nothing from that commit or later is included.

## Unreleased

**Added**
- `live-bridge/mcp_http.py`: the same 28 tools over MCP Streamable HTTP (standard library only), for clients that cannot launch a stdio server, such as the llama.cpp web UI. Listens on 127.0.0.1:8766, checks the Host header, and refuses any Origin that is not llama-ui (ports 8082 and 18082) or one passed with `--origin`.
- `install.ps1` copies it and writes `start-mcp-http.cmd`; `uninstall.ps1` removes both.
- `tests/test_mcp_http.py`: 23 tests against a fake bridge.

## 0.4.0

**Added**
- `arcgis_add_element`, `arcgis_delete_elements`, `arcgis_set_element`, `arcgis_arrange_elements`, `arcgis_set_grid`.
- `arcgis_set_renderer` (unique values, graduated colors, single symbol) and `arcgis_set_layer_properties`.
- `arcgis_layout_style`: save the look of a layout and apply it to others. Layout commands accept `layouts`.
- `BRIDGE_AI_HOME` runs a second Pro with its own port, token and log.
- Server instructions for MCP clients.

**Changed**
- The add-in is now called BridgeAIArcGISPro and has a new id; the installer removes the old `ProSimpleMapExport` file.
- Undo reverts everything one command changed. A command that fails halfway is rolled back.
- The box of a map frame no longer includes its grid labels, so margins are measured from the map edge.
- Elements are listed from back to front. The default margin is 10 mm in any page unit.

## 0.2.3

**Added**
- Layout tools: list, move, resize, text style, open, save (`LayoutCommands.cs`).
- Layer tools: list layers, color/width/dash, labels.
- Generic CIM read/write with merge patches, and an undo stack with JSON backups.
- Ribbon tab with a Connect toggle and a port box (locked while connected). Default port 4004, was 5005.
- Geoprocessing runs as a job that can be followed and cancelled (`arcgis_gp_status`); `arcgis_open_map`.
- Graticule template, installer (Claude Code, Antigravity, ChatGPT desktop/Codex), uninstaller, MCP server tests.

**Security**
- Per-user random token; requests with an `Origin` header or an unexpected `Host` are refused; CORS header removed.
- Request size and time limits.
- `run_gp` no longer overwrites outputs by default and blocks delete/truncate tools unless explicitly allowed.
- A geoprocessing tool that fails is now reported to the client as an error.

**Changed**
- While a tool runs, other commands answer "busy" instead of being queued.
- An unknown map name is an error; it no longer falls back to the active map.
- `zoom_to` opens the map tab itself and leaves layouts alone.
- All user-facing text is in English. Log moved to `~/.cli-anything`.

**Removed**
- The Export PDF ribbon button (`arcgis_export_layout` remains).
- Upstream demos, images, skill file and registry entry, which described the old bridge.
