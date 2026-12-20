# Changes from upstream

Based on Jasper0122/CLI-Anything-Arcgis-Pro v0.1.0 (commit `26a7d3e`, Apache-2.0).
Upstream moved to PolyForm Noncommercial in commit `042ea61`; nothing from that commit or later is included.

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
