param([string]$Assembly = 'Assembly-CSharp', [string[]]$Types, [string]$Methods = '.', [switch]$IL)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$managed = Join-Path $root 'Probably Stolen_Data/Managed'
[void][Reflection.Assembly]::LoadFrom((Join-Path $managed 'Unity.Burst.Cecil.dll'))
$path = if ($Assembly -eq 'OneKeyStash') { (Join-Path $root '../../workshop/content/4348910/3829320566/OneKeyStash.dll') } else { Join-Path $managed ($Assembly + '.dll') }
$a = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
foreach ($name in $Types) {
    $t = $a.MainModule.GetType($name)
    if (-not $t) { $a.MainModule.Types | Where-Object { $_.Name -match $name } | ForEach-Object FullName; continue }
    "TYPE $($t.FullName) : $($t.BaseType)"
    $t.Fields | ForEach-Object { 'FIELD ' + $_.ToString() + ' public=' + $_.IsPublic }
    foreach ($m in $t.Methods | Where-Object Name -Match $Methods) {
        'METHOD ' + $m.ToString() + ' public=' + $m.IsPublic
        if ($IL -and $m.HasBody) { $m.Body.Instructions | ForEach-Object ToString }
    }
}
