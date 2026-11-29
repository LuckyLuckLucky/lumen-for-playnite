# Packs a Lumen release: Lumen-<version>.pext (plugin) + Lumen-<version>.pthm (theme) via Playnite's Toolbox,
# plus Lumen-<version>.zip (both packages + README + LICENSE if present) and SHA256SUMS.txt, all in dist\<version>\.
# Version = plugin\extension.yaml; HubPanels.Version and the What's new text must match (checked), the theme gets the same version.
# Author / RepoUrl are written into the packed manifests only (sources stay as they are). Playnite does not need to be closed.
param(
    [string]$Author = 'LuckyLuckLucky',   # public author name for both manifests (empty = keep the one in the source yaml)
    [string]$RepoUrl = 'https://github.com/LuckyLuckLucky/lumen-for-playnite',   # public project link; '' = no link
    [string]$Toolbox = "$env:LOCALAPPDATA\Playnite\Toolbox.exe",
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$yamlPlugin = Join-Path $root 'plugin\extension.yaml'
$yamlTheme = Join-Path $root 'theme\Lumen\theme.yaml'
if (-not (Test-Path $Toolbox)) { throw "Playnite Toolbox not found: $Toolbox (pass -Toolbox <path>)" }

# ---- version check (three places must match, see CLAUDE.md) ----
$ver = ((Get-Content $yamlPlugin -Encoding UTF8) | Where-Object { $_ -match '^Version:\s*(\S+)' } | Select-Object -First 1) -replace '^Version:\s*', ''
$panels = Get-Content (Join-Path $root 'plugin\src\HubPanels.cs') -Raw -Encoding UTF8
$codeVer = [regex]::Match($panels, 'const string Version\s*=\s*"([^"]+)"').Groups[1].Value
$norm = { param($v) ($v -replace '^v', '') -replace '(\.0)+$', '' }   # 4.0 == 4.0.0
if ((& $norm $codeVer) -ne (& $norm $ver)) { throw "Version mismatch: extension.yaml $ver vs HubPanels.Version $codeVer" }
if ($panels -notmatch [regex]::Escape($codeVer)) { throw "What's new does not mention $codeVer" }
"Version $ver"

$dist = Join-Path $root "dist\$ver"
$stage = Join-Path $dist '_stage'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

function Set-Manifest([string]$file) {
    $lines = Get-Content $file -Encoding UTF8
    $out = New-Object System.Collections.Generic.List[string]
    $skip = $false
    foreach ($l in $lines) {
        if ($skip) { if ($l -match '^\s') { continue } else { $skip = $false } }
        if ($l -match '^Links:') { $skip = $true; continue }          # local/old links never ship
        if ($Author -and $l -match '^Author:') { $l = "Author: $Author" }
        if ($l -match '^Version:') { $l = "Version: $ver" }
        $out.Add($l)
    }
    if ($RepoUrl) { $out.Add('Links:'); $out.Add('  - Name: Project page'); $out.Add("    Url: $RepoUrl") }
    $bad = $out | Where-Object { $_ -match 'file:///|C:\\|C:/' }
    if ($bad) { throw "Local path left in $file : $bad" }
    [IO.File]::WriteAllLines($file, $out, (New-Object Text.UTF8Encoding($false)))
}

function Invoke-Pack([string]$dir, [string]$ext, [string]$name) {
    $o = Join-Path $stage "out-$ext"; New-Item -ItemType Directory -Force $o | Out-Null
    & $Toolbox pack $dir $o | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Toolbox pack failed for $dir ($LASTEXITCODE)" }
    $f = Get-ChildItem $o -Filter "*.$ext" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $f) { throw "Toolbox produced no .$ext" }
    $dst = Join-Path $dist $name; Move-Item $f.FullName $dst -Force; $dst
}

# ---- plugin ----
if (-not $SkipBuild) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'plugin\build.ps1') -NoInstall | Out-Host; if ($LASTEXITCODE) { throw 'plugin build failed' } }
$pdir = Join-Path $stage 'ConsoleHub'
Copy-Item (Join-Path $root 'plugin\bin') $pdir -Recurse
Get-ChildItem $pdir -Recurse -Include *.pdb | Remove-Item -Force
Set-Manifest (Join-Path $pdir 'extension.yaml')
$pext = Invoke-Pack $pdir 'pext' "Lumen-$ver.pext"

# ---- theme ----
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'theme\deploy-theme.ps1') -NoInstall | Out-Host
if ($LASTEXITCODE) { throw 'theme validation failed' }
$tdir = Join-Path $stage 'Lumen'
Copy-Item (Join-Path $root 'theme\Lumen') $tdir -Recurse
Get-ChildItem $tdir -Recurse -Include *.csproj, *.sln, *.user, *.pdb | Remove-Item -Force   # editor project files, not needed by Playnite
foreach ($d in 'bin', 'obj', '.vs') { if (Test-Path (Join-Path $tdir $d)) { Remove-Item (Join-Path $tdir $d) -Recurse -Force } }
Set-Manifest (Join-Path $tdir 'theme.yaml')
$pthm = Invoke-Pack $tdir 'pthm' "Lumen-$ver.pthm"

# ---- release zip ----
$z = Join-Path $stage 'zip'; New-Item -ItemType Directory -Force $z | Out-Null
Copy-Item $pext, $pthm $z
Copy-Item (Join-Path $PSScriptRoot 'RELEASE-README.md') (Join-Path $z 'README.md')
if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') $z }
$zip = Join-Path $dist "Lumen-$ver.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($z, $zip)

Remove-Item $stage -Recurse -Force
$sums = Get-ChildItem $dist -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
[IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), $sums)
Get-ChildItem $dist -File | ForEach-Object { '{0,-24} {1,10:N0} bytes' -f $_.Name, $_.Length }
"Release ready -> $dist"
