# Remove the add-in and MCP server. Undo backups, the log and templates stay in ~\.cli-anything.
$addin = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'ArcGIS\AddIns\ArcGISPro\ProSimpleMapExport.esriAddinX'
$root = Join-Path $env:USERPROFILE '.cli-anything'
foreach ($f in $addin, (Join-Path $root 'arcgis-live-bridge\mcp_server.py'), (Join-Path $root 'arcgis-bridge.token')) {
    if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f; Write-Host "Removed $f" }
}
Write-Host 'Now restart ArcGIS Pro and remove the "arcgis-pro" entry from your AI client (Claude Code: claude mcp remove arcgis-pro).'
