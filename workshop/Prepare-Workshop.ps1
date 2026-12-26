#requires -Version 7.0
param([switch]$Install)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$build = Join-Path $project 'dist/SmartStash'
[xml]$manifest = Get-Content -LiteralPath (Join-Path $project 'manifest.xml') -Raw
$version = [string]$manifest.Manifest.ModVersion
$preview = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'assets/preview-stash-and-stock.jpg')
if ($preview.Length -ge 1MB) { throw 'Workshop cover must be smaller than 1 MB.' }
if ($manifest.Manifest.ID -cne 'local.smart_stash' -or $version -notmatch '^\d+\.\d+\.\d+$') {
    throw 'Expected the existing Smart Stash ID and a numeric release version.'
}

foreach ($locale in 'zh-CN', 'en') {
    foreach ($field in 'title', 'description') {
        $path = Join-Path $PSScriptRoot "$field.$locale.txt"
        $value = (Get-Content -LiteralPath $path -Raw -Encoding utf8).Trim()
        $limit = if ($field -eq 'title') { 129 } else { 8000 }
        if (!$value -or [Text.Encoding]::UTF8.GetByteCount($value) -ge $limit) {
            throw "Invalid Workshop metadata length: $field.$locale.txt"
        }
    }
}

& (Join-Path $project 'build.ps1') -Check -Install:$Install

$release = Join-Path $project "dist/workshop/$version"
$staged = Join-Path $release 'SmartStash'
New-Item -ItemType Directory -Force -Path $staged | Out-Null
foreach ($name in 'manifest.xml', 'SmartStash.dll', 'README.md', 'LICENSE') {
    Copy-Item -LiteralPath (Join-Path $build $name) -Destination $staged -Force
}
$translations = Join-Path $staged 'Localization'
New-Item -ItemType Directory -Force -Path $translations | Out-Null
Get-ChildItem -LiteralPath (Join-Path $project 'Localization') -Filter '*.csv' -File |
    Copy-Item -Destination $translations -Force

$docs = Join-Path $staged 'docs'
New-Item -ItemType Directory -Force -Path $docs | Out-Null
foreach ($name in 'TESTING.md', 'PROVENANCE.md', 'SPECIAL_AREAS.md') {
    Copy-Item -LiteralPath (Join-Path $build "docs/$name") -Destination $docs -Force
}

Copy-Item -LiteralPath $preview.FullName -Destination (Join-Path $release "preview.jpg") -Force
$archive = Join-Path $release "SmartStash-$version.zip"
Compress-Archive -LiteralPath $staged -DestinationPath $archive -Force
$hashes = @(Get-ChildItem -LiteralPath $staged -Recurse -File | Sort-Object FullName) + @(Get-Item -LiteralPath $archive)
$hashes | Get-FileHash | ForEach-Object {
    "$($_.Hash)  $([IO.Path]::GetRelativePath($release, $_.Path))"
} | Set-Content -LiteralPath (Join-Path $release "SmartStash-$version.sha256.txt") -Encoding utf8
Write-Output "Workshop content: $staged"
Write-Output "Manual install: $archive"
