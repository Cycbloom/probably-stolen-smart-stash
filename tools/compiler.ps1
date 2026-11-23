$candidates = @(
    'D:/Microsoft Visual Studio/Vs/Msbuild/Current/Bin/Roslyn/csc.exe',
    (Join-Path $env:ProgramFiles 'Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/Roslyn/csc.exe'),
    (Join-Path $env:ProgramFiles 'Microsoft Visual Studio/2022/Professional/MSBuild/Current/Bin/Roslyn/csc.exe'),
    (Join-Path $env:ProgramFiles 'Microsoft Visual Studio/2022/BuildTools/MSBuild/Current/Bin/Roslyn/csc.exe')
)
foreach ($candidate in $candidates) { if (Test-Path -LiteralPath $candidate) { return $candidate } }
throw 'A modern Roslyn csc.exe is required to consume the game GridShape interface. Install Visual Studio Build Tools or add its csc path to tools/compiler.ps1.'
