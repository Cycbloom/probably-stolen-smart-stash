param([switch]$Check, [switch]$Install, [switch]$UiSmoke, [switch]$Profile)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$managed = Join-Path $root 'Probably Stolen_Data/Managed'
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2'
$compiler = & (Join-Path $PSScriptRoot 'tools/compiler.ps1')
$out = Join-Path $PSScriptRoot 'obj/SmartStash.dll'
New-Item -ItemType Directory -Force -Path (Split-Path $out) | Out-Null
$refs = 'Assembly-CSharp','0Harmony','UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','Unity.TextMeshPro','UnityEngine.InputLegacyModule','UnityEngine.UIModule','UnityEngine.TextRenderingModule'
$arguments = '/noconfig','/nologo','/target:library','/platform:x64','/optimize+','/codepage:65001','/nostdlib+',
    "/out:$out","/r:$framework/mscorlib.dll","/r:$framework/System.dll","/r:$framework/System.Core.dll","/r:$framework/Facades/netstandard.dll"
$arguments += @($refs | ForEach-Object { "/r:$managed/$_.dll" })
if ($UiSmoke) { $arguments += '/define:UI_SMOKE' }
if ($Profile) { $arguments += '/define:STASH_PROFILE' }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName)
& $compiler @arguments @sources
if ($LASTEXITCODE -ne 0) { throw 'SmartStash compilation failed.' }
if ($Check) { & (Join-Path $PSScriptRoot 'tools/verify.ps1') -Binary $out -Managed $managed }
$dist = Join-Path $PSScriptRoot 'dist/SmartStash'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
Copy-Item -LiteralPath $out,(Join-Path $PSScriptRoot 'manifest.xml'),(Join-Path $PSScriptRoot 'README.md'),(Join-Path $PSScriptRoot 'LICENSE') -Destination $dist -Force
$localization = Join-Path $PSScriptRoot 'Localization'
Copy-Item -LiteralPath $localization -Destination $dist -Recurse -Force
$distDocs = Join-Path $dist 'docs'
New-Item -ItemType Directory -Force -Path $distDocs | Out-Null
foreach ($name in 'TESTING.md','PROVENANCE.md','SPECIAL_AREAS.md') { Copy-Item -LiteralPath (Join-Path $PSScriptRoot "docs/$name") -Destination $distDocs -Force }
if ($Install) {
    if (Get-Process -Name 'Probably Stolen' -ErrorAction SilentlyContinue) { throw 'Close the game before installation; build is ready in dist.' }
    $target = Join-Path $root 'Mods/SmartStash'
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item -LiteralPath (Join-Path $dist 'SmartStash.dll'),(Join-Path $dist 'manifest.xml'),(Join-Path $dist 'README.md'),(Join-Path $dist 'LICENSE') -Destination $target -Force
    Copy-Item -LiteralPath (Join-Path $dist 'Localization') -Destination $target -Recurse -Force
    $targetDocs = Join-Path $target 'docs'
    New-Item -ItemType Directory -Force -Path $targetDocs | Out-Null
    foreach ($name in 'TESTING.md','PROVENANCE.md','SPECIAL_AREAS.md') { Copy-Item -LiteralPath (Join-Path $distDocs $name) -Destination $targetDocs -Force }
    Write-Output "Installed: $target"
}
Write-Output "Built: $dist"
Write-Output "SHA256: $((Get-FileHash -LiteralPath $out).Hash)"
