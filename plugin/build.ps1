# Builds the Lumen plugin (ConsoleHub.dll) with the Roslyn compiler (csc) and installs it into Playnite.
# Needs: Playnite 10 installed (for Playnite.SDK.dll) and a Roslyn csc.exe - from Visual Studio / Build Tools (found via vswhere),
# or pass -Csc <path>, or set the LUMEN_CSC environment variable. No MSBuild project, no NuGet.
param([switch]$NoInstall, [string]$Csc = $env:LUMEN_CSC)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
if (-not $Csc -or -not (Test-Path $Csc)) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $Csc = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    }
}
if (-not $Csc -or -not (Test-Path $Csc)) { throw 'csc.exe not found: install Visual Studio or the "Build Tools for Visual Studio" (C# compiler), or pass -Csc <path to Roslyn csc.exe>' }
$fw = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319'
$pn = "$env:LOCALAPPDATA\Playnite"
if (-not (Test-Path "$pn\Playnite.SDK.dll")) { throw "Playnite.SDK.dll not found in $pn - install Playnite 10 first" }
$out = Join-Path $here 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
$refs = @("$pn\Playnite.SDK.dll", "$fw\System.dll", "$fw\System.Core.dll", "$fw\System.Xml.dll", "$fw\System.Xml.Linq.dll", "$fw\System.Xaml.dll",
          "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Windows.Forms.dll",
          "$fw\System.Drawing.dll", "$fw\Microsoft.CSharp.dll", "$fw\System.Management.dll", "$fw\mscorlib.dll", "$fw\WPF\UIAutomationProvider.dll", "$fw\System.Web.Extensions.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\Microsoft.VisualBasic.dll")
$cscArgs = @('/nologo', '/target:library', '/optimize+', '/langversion:7.3', '/nostdlib+', '/noconfig', "/out:$out\ConsoleHub.dll", '/warn:3', '/nowarn:1701,1702')
$cscArgs += $refs | ForEach-Object { "/reference:$_" }
$cscArgs += Get-ChildItem "$here\src" -Recurse -Filter *.cs | ForEach-Object FullName
& $Csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
Copy-Item "$here\extension.yaml", "$here\emulation.json", "$here\localgames.json", "$here\formats.json", "$here\recomps.json", "$here\models.json" $out -Force
Copy-Item "$here\strings.*.json" $out -Force   # N8: every language table
if (Test-Path "$here\icon.png") { Copy-Item "$here\icon.png" $out -Force }
if (Test-Path "$here\assets") { Copy-Item "$here\assets" $out -Recurse -Force }
# P3: Mona Sans (OFL) ships inside the plugin - the theme package (.pthm) never contains a Fonts folder
$fonts = Join-Path $out 'assets\fonts'; New-Item -ItemType Directory -Force $fonts | Out-Null
Copy-Item "$here\..\theme\Lumen\Fonts\MonaSans*.ttf", "$here\..\theme\Lumen\Fonts\OFL.txt" $fonts -Force
"Build OK -> $out\ConsoleHub.dll"
if (-not $NoInstall) {
    if (Get-Process Playnite.DesktopApp, Playnite.FullscreenApp -ErrorAction SilentlyContinue) { throw 'Playnite is running - close it first' }
    $dst = "$env:APPDATA\Playnite\Extensions\ConsoleHub"
    New-Item -ItemType Directory -Force $dst | Out-Null
    Copy-Item "$out\*" $dst -Recurse -Force
    "Installed -> $dst"
}
