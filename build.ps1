param([switch]$Check, [switch]$Install)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$managed = Join-Path $root 'Probably Stolen_Data/Managed'
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2'
$compiler = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$out = Join-Path $PSScriptRoot 'obj/SmartStash.dll'
New-Item -ItemType Directory -Force -Path (Split-Path $out) | Out-Null
$refs = 'Assembly-CSharp','0Harmony','UnityEngine','UnityEngine.CoreModule','UnityEngine.UI','Unity.TextMeshPro','UnityEngine.InputLegacyModule','UnityEngine.UIModule','UnityEngine.TextRenderingModule'
$arguments = '/noconfig','/nologo','/target:library','/platform:x64','/optimize+','/codepage:65001','/nostdlib+',
    "/out:$out","/r:$framework/mscorlib.dll","/r:$framework/System.dll","/r:$framework/System.Core.dll","/r:$framework/Facades/netstandard.dll"
$arguments += @($refs | ForEach-Object { "/r:$managed/$_.dll" })
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName)
& $compiler @arguments @sources
if ($LASTEXITCODE -ne 0) { throw 'SmartStash compilation failed.' }
if ($Check) { & (Join-Path $PSScriptRoot 'tools/verify.ps1') -Binary $out -Managed $managed }
$dist = Join-Path $PSScriptRoot 'dist/SmartStash'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
Copy-Item -LiteralPath $out,(Join-Path $PSScriptRoot 'manifest.xml'),(Join-Path $PSScriptRoot 'README.md') -Destination $dist -Force
if ($Install) {
    if (Get-Process -Name 'Probably Stolen' -ErrorAction SilentlyContinue) { throw 'Close the game before installation; build is ready in dist.' }
    $target = Join-Path $root 'Mods/SmartStash'
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item -LiteralPath (Join-Path $dist 'SmartStash.dll'),(Join-Path $dist 'manifest.xml'),(Join-Path $dist 'README.md') -Destination $target -Force
    Write-Output "Installed: $target"
}
Write-Output "Built: $dist"
Write-Output "SHA256: $((Get-FileHash -LiteralPath $out).Hash)"
