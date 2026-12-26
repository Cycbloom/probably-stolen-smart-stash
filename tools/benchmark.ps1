param([string]$Binary = "$PSScriptRoot/../obj/SmartStash.dll", [string]$Baseline, [ValidateRange(1,20)][int]$Rounds = 1)
$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path "$PSScriptRoot/../../../Probably Stolen_Data/Managed").Path
$compiler = & "$PSScriptRoot/compiler.ps1"
$dir = "$PSScriptRoot/../obj/bench"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
Copy-Item -LiteralPath $Binary -Destination "$dir/SmartStash.dll" -Force
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2'
$test = "$dir/SmartStash.Tests.exe"
& $compiler /noconfig /nologo /optimize+ /t:exe /platform:x64 /codepage:65001 /nostdlib+ "/out:$test" "/r:$dir/SmartStash.dll" "/r:$managed/Assembly-CSharp.dll" "/r:$managed/UnityEngine.CoreModule.dll" "/r:$framework/mscorlib.dll" "/r:$framework/System.dll" "/r:$framework/System.Core.dll" "/r:$framework/Facades/netstandard.dll" "$PSScriptRoot/Benchmark.cs" "$PSScriptRoot/../tests/PreviewTests.cs"
if ($LASTEXITCODE) { throw 'Benchmark compilation failed' }
$reference = $null
for ($i = 1; $i -le $Rounds; $i++) {
    $runs = if (!$Baseline) { 'current' } elseif ($i % 2) { 'baseline','current' } else { 'current','baseline' }
    foreach ($label in $runs) {
        $source = if ($label -eq 'baseline') { $Baseline } else { $Binary }
        Copy-Item -LiteralPath $source -Destination "$dir/SmartStash.dll" -Force
        $hash = (Get-FileHash "$dir/SmartStash.dll").Hash
        Write-Output "$label $i $hash"
        $lines = @(python "$PSScriptRoot/run-mono-tests.py" $test)
        if ($LASTEXITCODE) { $lines; throw 'Benchmark failed' }
        $lines | Set-Content -LiteralPath "$dir/$label-$i.txt"
        $lines | Where-Object { $_ -match ' median=' }
        $traces = @($lines | Where-Object { $_ -match ' trace=' } | ForEach-Object { $_ -replace ' .*?trace=', ' ' })
        if ($traces.Count -ne 102) { throw 'Incomplete benchmark' }
        if ($null -eq $reference) { $reference = $traces }
        elseif (($traces -join "`n") -cne ($reference -join "`n")) { throw "Result mismatch in $label $i" }
    }
}
Write-Output 'PASS: 6 workloads and 96 counter scenarios'
