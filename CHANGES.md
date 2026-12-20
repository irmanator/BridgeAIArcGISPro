# Changes from upstream

Based on Jasper0122/CLI-Anything-Arcgis-Pro v0.1.0 (commit `26a7d3e`, Apache-2.0).
Upstream moved to PolyForm Noncommercial in commit `042ea61`; nothing from that commit or later is included.

## 0.2.0

**Added**
- Layout tools: list, move, resize, text style, open, save (`LayoutCommands.cs`).
- Layer tools: list layers, color/width/dash, labels.
- Generic CIM read/write with merge patches, and an undo stack with JSON backups.
- Graticule template, installer, uninstaller, MCP server tests.

**Security**
- Per-user random token; requests with an `Origin` header or an unexpected `Host` are refused; CORS header removed.
- Request size and time limits.
- `run_gp` no longer overwrites outputs by default and blocks delete/truncate tools unless explicitly allowed.
- A geoprocessing tool that fails is now reported to the client as an error.

**Changed**
- All user-facing text is in English. Log moved to `~/.cli-anything`.

**Removed**
- Upstream demos, images, skill file and registry entry, which described the old bridge.
