param([string]$Binary, [string]$Managed)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
python (Join-Path $PSScriptRoot 'verify-localization.py')
if ($LASTEXITCODE -ne 0) { throw 'Localization validation failed.' }
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2'
$compiler = & (Join-Path $PSScriptRoot 'compiler.ps1')
$test = Join-Path $project 'obj/SmartStash.Tests.exe'
$testSources = @(Get-ChildItem -LiteralPath (Join-Path $project 'tests') -Filter '*.cs' -File | ForEach-Object FullName)
& $compiler /noconfig /nologo /t:exe /platform:x64 /codepage:65001 /nostdlib+ "/out:$test" "/r:$Binary" "/r:$Managed/Assembly-CSharp.dll" "/r:$Managed/0Harmony.dll" "/r:$Managed/UnityEngine.CoreModule.dll" "/r:$framework/mscorlib.dll" "/r:$framework/System.dll" "/r:$framework/System.Core.dll" "/r:$framework/Facades/netstandard.dll" @testSources
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
python (Join-Path $PSScriptRoot 'run-mono-tests.py') $test
if ($LASTEXITCODE -ne 0) { throw 'Regression tests failed.' }
[void][Reflection.Assembly]::LoadFrom((Join-Path $Managed 'DseCecil.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $Managed 'Assembly-CSharp.dll'))
$allowed = [string[]]@(Get-ChildItem -LiteralPath $Managed -Filter '*.dll' | ForEach-Object BaseName)
$scanRoot = Join-Path $project 'obj/scan/SmartStash'
New-Item -ItemType Directory -Force -Path $scanRoot | Out-Null
Copy-Item -LiteralPath $Binary,(Join-Path $project 'manifest.xml') -Destination $scanRoot -Force
$result = [ModScanner]::Scan([string[]]@((Join-Path $scanRoot 'SmartStash.dll')), $allowed, $scanRoot, $true)
[xml]$manifest = Get-Content -LiteralPath (Join-Path $project 'manifest.xml') -Raw
$declared = [string[]]@($manifest.Manifest.Capabilities.Capability | Where-Object { $_ })
$undeclared = @([ModCapability]::Undeclared([string[]]@($result.Capabilities), $declared))
if ($result.Refused -or $result.HardFlags.Count -gt 0 -or $result.Capabilities.Count -gt 0 -or $declared.Count -gt 0 -or $undeclared.Count -gt 0) {
    throw "ModScanner: $($result.Error) $($result.FormatFindings(40))"
}
if (@($manifest.Manifest.Prerequisites.Mod | Where-Object { $_ }).Count -gt 0) { throw 'Standalone mod must not have prerequisites.' }
Write-Output "PASS: native ModScanner ($($result.MethodsScanned) methods, $($result.HardFlags.Count) hard flags, $($result.Capabilities.Count) capabilities, $($result.Pending.Count) guarded game-API calls)"
