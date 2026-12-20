<#
.SYNOPSIS
  Install BridgeAIArcGISPro for the current user (no admin rights needed).
.EXAMPLE
  .\install.ps1                        # install, then print the MCP settings
  .\install.ps1 -Register Claude       # also register with Claude Code
  .\install.ps1 -Register Antigravity  # also register with Google Antigravity
  .\install.ps1 -Register ChatGPT      # ChatGPT desktop app, Codex CLI and the Codex IDE extension
#>
param(
    [ValidateSet('None', 'Claude', 'Antigravity', 'ChatGPT')][string]$Register = 'None',
    [string]$InstallRoot = (Join-Path $env:USERPROFILE '.cli-anything'),
    [string]$AddInDir = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'ArcGIS\AddIns\ArcGISPro'),
    [string]$AntigravityConfig = (Join-Path $env:USERPROFILE '.gemini\config\mcp_config.json'),
    [string]$CodexConfig = (Join-Path $(if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }) 'config.toml')
)
$ErrorActionPreference = 'Stop'
$name = 'BridgeAIArcGISPro.esriAddinX'
$bridge = Join-Path $PSScriptRoot 'live-bridge'

# 1. ArcGIS Pro
$pro = $null
foreach ($k in 'HKLM:\SOFTWARE\ESRI\ArcGISPro', 'HKCU:\SOFTWARE\ESRI\ArcGISPro') {
    if (-not $pro -and (Test-Path $k)) { $pro = (Get-ItemProperty $k).InstallDir }
}
if (-not $pro -or -not (Test-Path (Join-Path $pro 'bin\ArcGISPro.exe'))) { throw 'ArcGIS Pro was not found on this computer.' }
Write-Host "ArcGIS Pro: $pro"

# 2. Add-in: use the prebuilt file from a release if present, otherwise build it
$addin = Join-Path $PSScriptRoot $name
if (-not (Test-Path $addin)) {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "No prebuilt $name next to this script and no .NET SDK to build it. Use the release zip, or install the .NET 8 SDK."
    }
    $proj = Join-Path $bridge 'BridgeAIArcGISPro'
    $addin = Join-Path $proj "bin\Release\$name"
    if (Test-Path $addin) { Remove-Item -LiteralPath $addin }
    $proDir = $pro.TrimEnd('\') + '/'
    & dotnet build (Join-Path $proj 'BridgeAIArcGISPro.csproj') -c Release "-p:ArcGISProInstallDir=$proDir" | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $addin)) { throw 'Building the add-in failed.' }
}

# 3. Copy files
$server = Join-Path $InstallRoot 'arcgis-live-bridge\mcp_server.py'
$templates = Join-Path $InstallRoot 'arcgis-templates'
foreach ($d in $AddInDir, (Split-Path $server), $templates) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
Copy-Item -LiteralPath $addin -Destination (Join-Path $AddInDir $name) -Force
# Versions before 0.4 used another file name; two copies would compete for the port.
$old = Join-Path $AddInDir 'ProSimpleMapExport.esriAddinX'
if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old; Write-Host "Removed the old add-in: $old" }
Copy-Item -LiteralPath (Join-Path $bridge 'mcp_server.py') -Destination $server -Force
Copy-Item -LiteralPath (Join-Path $bridge 'mcp_http.py') -Destination (Join-Path (Split-Path $server) 'mcp_http.py') -Force
Copy-Item -Path (Join-Path $bridge 'templates\*.json') -Destination $templates -Force
Write-Host "Add-in:     $(Join-Path $AddInDir $name)"
Write-Host "MCP server: $server"

# 4. MCP client. The server only needs the standard library, so ArcGIS Pro's own Python is enough.
$python = (Join-Path $pro 'bin\Python\envs\arcgispro-py3\python.exe').Replace('\', '/')
$serverArg = $server.Replace('\', '/')

# Launcher for clients that only accept an HTTP MCP server (for example the llama.cpp web UI).
$httpPy = Join-Path (Split-Path $server) 'mcp_http.py'
$launcher = Join-Path $InstallRoot 'start-mcp-http.cmd'
$cmdText = "@echo off`r`ntitle BridgeAIArcGISPro MCP over HTTP`r`n`"$($python.Replace('/', '\'))`" `"$httpPy`" %*`r`npause`r`n"
[System.IO.File]::WriteAllText($launcher, $cmdText, (New-Object System.Text.ASCIIEncoding))
$entry = [pscustomobject]@{ command = $python; args = @($serverArg) }
if ($Register -eq 'Claude') {
    & claude mcp add arcgis-pro --scope user -- $python $serverArg
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Claude Code did not accept the entry (already registered?). Check: claude mcp list' }
}
elseif ($Register -eq 'Antigravity') {
    $cfg = [pscustomobject]@{}
    if ((Test-Path $AntigravityConfig) -and (Get-Item $AntigravityConfig).Length -gt 0) {
        $cfg = Get-Content -LiteralPath $AntigravityConfig -Raw -Encoding UTF8 | ConvertFrom-Json
        Copy-Item -LiteralPath $AntigravityConfig -Destination "$AntigravityConfig.bak" -Force
    }
    if (-not $cfg.PSObject.Properties['mcpServers']) { $cfg | Add-Member mcpServers ([pscustomobject]@{}) }
    $cfg.mcpServers | Add-Member 'arcgis-pro' $entry -Force
    New-Item -ItemType Directory -Force -Path (Split-Path $AntigravityConfig) | Out-Null
    [IO.File]::WriteAllText($AntigravityConfig, ($cfg | ConvertTo-Json -Depth 50))   # UTF-8, no BOM
    Write-Host "Registered in $AntigravityConfig"
}
elseif ($Register -eq 'ChatGPT') {
    # The ChatGPT desktop app, Codex CLI and IDE extension share this file. Only append: never rewrite the user's TOML.
    $toml = ''
    if (Test-Path $CodexConfig) { $toml = [IO.File]::ReadAllText($CodexConfig) }
    if ($toml -match '(?m)^\s*\[\s*mcp_servers\s*\.\s*["'']?arcgis-pro["'']?\s*\]') {
        Write-Warning "arcgis-pro is already in $CodexConfig; left unchanged. To register again, delete that section first."
    }
    else {
        if ($toml) { Copy-Item -LiteralPath $CodexConfig -Destination "$CodexConfig.bak" -Force }
        if ($toml -and -not $toml.EndsWith("`n")) { $toml += "`r`n" }
        if ($toml) { $toml += "`r`n" }
        $toml += (@('[mcp_servers.arcgis-pro]', "command = `"$python`"", "args = [`"$serverArg`"]", 'tool_timeout_sec = 180') -join "`r`n") + "`r`n"
        New-Item -ItemType Directory -Force -Path (Split-Path $CodexConfig) | Out-Null
        [IO.File]::WriteAllText($CodexConfig, $toml)   # UTF-8, no BOM
        Write-Host "Registered in $CodexConfig"
    }
}
else {
    Write-Host "`nAdd this to your MCP client's settings:`n"
    Write-Host ([pscustomobject]@{ mcpServers = [pscustomobject]@{ 'arcgis-pro' = $entry } } | ConvertTo-Json -Depth 5)
}
Write-Host "`nDone. Restart ArcGIS Pro and your AI client, open a project, then ask: ping ArcGIS Pro"
Write-Host "HTTP-only clients (llama.cpp web UI): double-click $launcher, then add http://127.0.0.1:8766/mcp as an MCP server."

