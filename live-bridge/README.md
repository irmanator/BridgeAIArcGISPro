# Live bridge (developer notes)

- Second Pro for testing: set `BRIDGE_AI_HOME` to an empty folder (with `arcgis-templates/` and `arcgis-bridge.json`) before starting Pro and `mcp_server.py`.
- `BridgeAIArcGISPro/`: the add-in (.NET 8, ArcGIS Pro SDK assemblies from the local Pro install).
  `BridgeServer.cs` is the loopback server and core commands, `GpJobs.cs` geoprocessing jobs, `Ribbon.cs` the Connect and Port controls,
  `LayoutCommands.cs` the layout, CIM and undo commands, `ElementCommands.cs` adding, deleting, arranging elements and grids,
  `SymbologyCommands.cs` renderers, layer state and layout styles.
- `mcp_server.py`: stdio MCP server, standard library only.
- `templates/`: CIM patches for `arcgis_set_definition` with `merge=true`.

Build with `dotnet build -c Release` in `BridgeAIArcGISPro/`; the result is `bin\Release\BridgeAIArcGISPro.esriAddinX`.

To add a command: add a `case` in `Dispatch`, a handler (inside `QueuedTask.Run`; pane and save calls need the UI dispatcher),
and a tool named `arcgis_<command>` in `mcp_server.py`, then bump `version` in `Config.daml`.
Wrap edits in `RunEdit`: it handles `layouts`, undo as one step and rollback. Call `Remember(...)` before changing anything.

JSON exported by ArcPy's CIM encoder contains placeholders such as `"callout": "CIMCallout"`. Remove them before using it here.
The DLL must sit in `Install\` inside the package, otherwise Pro shows the ribbon but never loads the code.
