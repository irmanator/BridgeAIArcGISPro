# Live bridge (developer notes)

- `ProSimpleMapExport/`: the add-in (.NET 8, ArcGIS Pro SDK assemblies from the local Pro install).
  `BridgeServer.cs` is the loopback server and core commands, `GpJobs.cs` geoprocessing jobs, `Ribbon.cs` the Connect and Port controls,
  `LayoutCommands.cs` the layout, CIM and undo commands.
- `mcp_server.py`: stdio MCP server, standard library only.
- `templates/`: CIM patches for `arcgis_set_definition` with `merge=true`.

Build with `dotnet build -c Release` in `ProSimpleMapExport/`; the result is `bin\Release\ProSimpleMapExport.esriAddinX`.

To add a command: add a `case` in `Dispatch`, a handler (inside `QueuedTask.Run`; pane and save calls need the UI dispatcher),
a tool and a `command_map` entry in `mcp_server.py`, then bump `version` in `Config.daml`. Call `Remember(...)` before changing anything.

JSON exported by ArcPy's CIM encoder contains placeholders such as `"callout": "CIMCallout"`. Remove them before using it here.
The DLL must sit in `Install\` inside the package, otherwise Pro shows the ribbon but never loads the code.
