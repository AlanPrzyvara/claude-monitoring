<#
.SYNOPSIS
  Builds a Velopack release (installer + update packages) of Claude Monitoring.

.EXAMPLE
  ./scripts/release.ps1 -Version 0.2.0

  Output in ./releases/<Version>: ClaudeMonitoring.App-win-Setup.exe, ClaudeMonitoring.App-<v>-full.nupkg (+ delta),
  releases.win.json, assets.win.json, RELEASES and the portable zip. Upload ALL of them to the GitHub release v<Version>.
  The delta is built against the newest earlier version folder in ./releases (its full package is copied in
  temporarily and removed afterwards, so each folder holds only its own version).
  Requires the Velopack CLI: dotnet tool install -g vpk, and the MSVC C++ build tools (NativeAOT hook exe).

.EXAMPLE
  ./scripts/release.ps1 -Version 0.5.0 -PreviousDir $env:RUNNER_TEMP/previous -OutputRoot $env:RUNNER_TEMP/releases

  Used by .github/workflows/release.yml: the previous release comes from `vpk download github` into -PreviousDir
  (any folder holding <id>-<v>-full.nupkg + releases.win.json) instead of a version folder in ./releases, and the
  output goes to <OutputRoot>/<Version>.
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Runtime = "win-x64",
    # folder with the previous release's full package + releases.win.json (default: newest earlier folder in OutputRoot)
    [string]$PreviousDir,
    # where the <Version> folder is created (default: ./releases)
    [string]$OutputRoot
)
$ErrorActionPreference = "Stop"
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versão inválida '$Version' (esperado X.Y.Z)" }
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path ([IO.Path]::GetTempPath()) "claude-monitoring-publish-$Version"
$releases = if ($OutputRoot) { [IO.Path]::GetFullPath($OutputRoot) } else { Join-Path $root "releases" }
$out = Join-Path $releases $Version

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw "vpk não encontrado. Instale com: dotnet tool install -g vpk" }
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Write-Host "==> dotnet publish $Version ($Runtime)"
$platform = if ($Runtime -like "*arm64*") { "ARM64" } else { "x64" }
dotnet publish (Join-Path $root "src/ClaudeMonitoring.App") -c Release -r $Runtime -p:Platform=$platform --self-contained true `
    -p:PublishReadyToRun=true -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou" }

# The hook runs on every Claude Code hook event: overwrite the JIT ClaudeMonitoring.Hook.exe with a NativeAOT
# build at the same path (installed hooks point at it). Needs the MSVC linker (VS "Desktop development with C++").
# ClaudeMonitoring.Hook.dll stays: the app's deps.json lists it (the app never loads it).
Write-Host "==> dotnet publish hook NativeAOT ($Runtime)"
dotnet publish (Join-Path $root "src/ClaudeMonitoring.Hook") -c Release -r $Runtime -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish (hook NativeAOT) falhou" }
# only the JIT exe used these; the pdb is now the AOT one (8+ MB, not shipped)
"deps.json", "runtimeconfig.json", "pdb" | ForEach-Object { Remove-Item (Join-Path $publish "ClaudeMonitoring.Hook.$_") -ErrorAction SilentlyContinue }

# previous version (highest folder below this one) → its full package + feed let vpk build the delta
New-Item -ItemType Directory -Force $out | Out-Null
$current = [version]$Version
if ($PreviousDir) {
    if (-not (Test-Path $PreviousDir -PathType Container)) { throw "-PreviousDir não existe: $PreviousDir" }
    $previous = Get-Item $PreviousDir
} else {
    $previous = Get-ChildItem $releases -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' -and [version]$_.Name -lt $current } |
        Sort-Object { [version]$_.Name } | Select-Object -Last 1
}
# only full packages of an EARLIER version (a re-run must not borrow its own version)
$fullPkgs = @(if ($previous) {
    Get-ChildItem $previous.FullName -File -Filter "*-full.nupkg" |
        Where-Object { $_.Name -match '-(\d+\.\d+\.\d+)-full\.nupkg$' -and [version]$Matches[1] -lt $current }
})
$borrowed = @()
if ($fullPkgs.Count -gt 0) {
    Write-Host "==> delta a partir de $($fullPkgs.Name -join ', ')"
    $items = $fullPkgs + @(Get-ChildItem $previous.FullName -File -Filter "releases.win.json")
    foreach ($f in $items) {
        $dest = Join-Path $out $f.Name
        if (-not (Test-Path $dest)) { Copy-Item $f.FullName $dest; if ($f.Name -like "*-full.nupkg") { $borrowed += $dest } }
    }
} else {
    Write-Host "==> sem versão anterior: só o pacote completo (sem delta)"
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
