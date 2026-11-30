<#
.SYNOPSIS
  Builds a Velopack release (installer + update packages) of Claude Monitoring.

.EXAMPLE
  ./scripts/release.ps1 -Version 0.2.0

  Output in ./releases/<Version>: ClaudeMonitoring.App-win-Setup.exe, ClaudeMonitoring.App-<v>-full.nupkg (+ delta),
  releases.win.json, assets.win.json, RELEASES and the portable zip. Upload ALL of them to the GitHub release v<Version>.
  The delta is built against the newest earlier version folder in ./releases (its full package is copied in
  temporarily and removed afterwards, so each folder holds only its own version).
  Requires the Velopack CLI: dotnet tool install -g vpk
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Runtime = "win-x64"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path ([IO.Path]::GetTempPath()) "claude-monitoring-publish-$Version"
$releases = Join-Path $root "releases"
$out = Join-Path $releases $Version

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw "vpk não encontrado. Instale com: dotnet tool install -g vpk" }
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Write-Host "==> dotnet publish $Version ($Runtime)"
$platform = if ($Runtime -like "*arm64*") { "ARM64" } else { "x64" }
dotnet publish (Join-Path $root "src/ClaudeMonitoring.App") -c Release -r $Runtime -p:Platform=$platform --self-contained true `
    -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou" }

# previous version (highest folder below this one) → its full package + feed let vpk build the delta
New-Item -ItemType Directory -Force $out | Out-Null
$current = [version]$Version
$previous = Get-ChildItem $releases -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' -and [version]$_.Name -lt $current } |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
$borrowed = @()
if ($previous) {
    Write-Host "==> delta a partir de $($previous.Name)"
    foreach ($f in Get-ChildItem $previous.FullName -File | Where-Object { $_.Name -like "*-full.nupkg" -or $_.Name -eq "releases.win.json" }) {
        $dest = Join-Path $out $f.Name
        if (-not (Test-Path $dest)) { Copy-Item $f.FullName $dest; if ($f.Name -like "*-full.nupkg") { $borrowed += $dest } }
    }
}

Write-Host "==> vpk pack"
# Pack id must NOT be "ClaudeMonitoring": Velopack installs to %LOCALAPPDATA%\<packId> and deletes it on uninstall,
# while the user's data lives in %LOCALAPPDATA%\ClaudeMonitoring.
vpk pack `
    --packId ClaudeMonitoring.App `
    --packVersion $Version `
    --packDir $publish `
    --mainExe ClaudeMonitoring.exe `
    --packTitle "Claude Monitoring" `
    --packAuthors AlanPrzyvara `
    --icon (Join-Path $root "src/ClaudeMonitoring.App/Assets/app.ico") `
    --shortcuts "Desktop,StartMenuRoot" `
    --runtime $Runtime `
    --outputDir $out
if ($LASTEXITCODE -ne 0) { throw "vpk pack falhou" }

Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
$borrowed | ForEach-Object { Remove-Item $_ -Force -ErrorAction SilentlyContinue } # already published with its own version
Write-Host "==> pronto: $out"
Get-ChildItem $out | Format-Table Name, @{ n = "MB"; e = { "{0:N1}" -f ($_.Length / 1MB) } } -AutoSize
