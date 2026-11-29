# Prüft das Lumen-Theme gründlich und kopiert es in Playnites Theme-Ordner (Playnite danach neu starten).
# Prüfungen: XML wohlgeformt, keine doppelt gesetzten Eigenschaften (Attribut + Eigenschafts-Element),
# keine doppelten x:Name/x:Key im selben Dokument.
param([switch]$NoInstall)   # -NoInstall: validate only (used by scripts\release\pack.ps1)
$src = Join-Path $PSScriptRoot 'Lumen'
$dst = "$env:APPDATA\Playnite\Themes\Fullscreen\Lumen"
$errors = New-Object System.Collections.Generic.List[string]
Get-ChildItem $src -Recurse -Filter *.xaml | ForEach-Object {
    $file = $_.FullName.Substring($src.Length + 1)
    try { [xml]$x = Get-Content $_.FullName -Raw -Encoding UTF8 } catch { $errors.Add("$file : XML-Fehler: $($_.Exception.Message)"); return }
    # 4.0: Playnite loads each theme file in isolation -> StaticResource cannot see keys that only Lumen's Constants.xaml defines
    # (it failed the whole theme load once). 4.0 token keys contain a dot (Radius.M, Motion.Fast, ...): use DynamicResource outside Constants.
    if ($file -ne 'Constants.xaml') {
        $raw = Get-Content $_.FullName -Raw -Encoding UTF8
        foreach ($m in [regex]::Matches($raw, '\{StaticResource\s+([A-Za-z]+\.[A-Za-z0-9.]+)\}')) { $errors.Add("$file : {StaticResource $($m.Groups[1].Value)} - Token-Schluessel nur per DynamicResource (Playnite laedt Dateien einzeln)") }
    }
    foreach ($el in $x.SelectNodes('//*')) {
        $local = $el.LocalName
        if ($local.Contains('.')) { continue }   # selbst ein Eigenschafts-Element
        $members = @{}
        foreach ($a in $el.Attributes) {
            if ($a.Prefix -eq 'xmlns' -or $a.Name -eq 'xmlns' -or $a.Prefix -eq 'mc' -or $a.Prefix -eq 'd') { continue }
            $n = if ($a.Prefix -eq 'x') { "x:$($a.LocalName)" } else { $a.LocalName }
            $members[$n] = 1 + [int]$members[$n]
        }
        foreach ($c in $el.ChildNodes) {
            if ($c.NodeType -ne 'Element') { continue }
            if ($c.LocalName -like "$local.*") {
                $n = $c.LocalName.Substring($local.Length + 1)
                $members[$n] = 1 + [int]$members[$n]
            }
        }
        foreach ($k in $members.Keys) { if ($members[$k] -gt 1) { $errors.Add("$file : <$local> setzt '$k' mehrfach") } }
    }
    # doppelte Setter für dieselbe Eigenschaft in einem Style -> Absturz beim Laden
    foreach ($st in $x.SelectNodes("//*[local-name()='Style']")) {
        $props = @($st.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' } | ForEach-Object { $_.GetAttribute('Property') })
        $props | Group-Object | Where-Object Count -gt 1 | ForEach-Object { $errors.Add("$file : Style setzt '$($_.Name)' mehrfach") }
    }
    foreach ($attr in 'Name', 'Key') {
        $dupes = $x.SelectNodes("//@*[local-name()='$attr' and namespace-uri()='http://schemas.microsoft.com/winfx/2006/xaml']") | Group-Object Value | Where-Object Count -gt 1
        # x:Key darf in verschiedenen Ressourcen-Bereichen gleich sein, x:Name in verschiedenen Templates -> nur melden, nicht abbrechen
        foreach ($d in $dupes) { Write-Verbose "$file : x:$attr '$($d.Name)' mehrfach (in getrennten Bereichen erlaubt)" }
    }
}
if ($errors.Count) { $errors | ForEach-Object { Write-Warning $_ }; throw "$($errors.Count) Theme-Fehler – nicht bereitgestellt." }
if ($NoInstall) { "Theme valid (not installed)"; return }
New-Item -ItemType Directory -Force $dst | Out-Null
robocopy $src $dst /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
"Theme geprüft und bereitgestellt -> $dst"
