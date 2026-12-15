#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Checks, without an IDE, that the analyzers and generators report each rule where it is broken.
.DESCRIPTION
    Builds the projects under eng/violations, which break every rule on purpose (the analyzer rules in both
    template shapes) and mark each offending line with "// expect <IDs>". Passes when the builds report exactly
    those diagnostics on exactly those lines: none missing, none extra. The generator rules have their own
    project because the compiler does not run analyzers once a build has errors.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$projects = @('Analyzers', 'Generators') | ForEach-Object { Join-Path $PSScriptRoot "violations/$_" }

# Expected: "<file>:<line>:<id>" for each id on each marked line.
$expected = foreach ($file in Get-ChildItem $projects -Filter *.cs) {
    $number = 0
    foreach ($line in Get-Content $file.FullName) {
        $number++
        if ($line -match '//\s*expect\s+(?<ids>VBB\d{4}(\s*,\s*VBB\d{4})*)') {
            foreach ($id in $Matches.ids -split '\s*,\s*') { "$($file.Name):${number}:$id" }
        }
    }
}

# The analyzer rules are warnings, so that build must succeed. The generator rules include errors, so that
# build must fail; its exit code is checked here rather than left to become this script's exit code.
$expectedExitCode = @{ Analyzers = 0; Generators = 1 }
$output = foreach ($project in $projects) {
    & dotnet build $project --configuration $Configuration --no-incremental -nologo '-p:NuGetAudit=false' 2>&1 | Out-String
    $name = Split-Path $project -Leaf
    $failed = [int]($LASTEXITCODE -ne 0)
    if ($failed -ne $expectedExitCode[$name]) {
        throw "The $name build $(if ($failed) { 'failed' } else { 'succeeded' }), but it was expected to $(if ($failed) { 'succeed' } else { 'fail' })."
    }
}
$output = $output -join [Environment]::NewLine
$actual = [regex]::Matches($output, '(?<file>[\w.]+\.cs)\((?<line>\d+),\d+\): (?:warning|error) (?<id>VBB\d{4})') |
    ForEach-Object { "$($_.Groups['file'].Value):$($_.Groups['line'].Value):$($_.Groups['id'].Value)" } |
    Sort-Object -Unique

$missing = @($expected | Where-Object { $_ -notin $actual })
$extra = @($actual | Where-Object { $_ -notin $expected })

foreach ($id in ($expected | ForEach-Object { ($_ -split ':')[2] } | Sort-Object -Unique)) {
    $count = @($actual | Where-Object { $_.EndsWith(":$id") }).Count
    Write-Host ('{0}  reported {1}x' -f $id, $count)
}

if ($missing.Count -gt 0 -or $extra.Count -gt 0) {
    $missing | ForEach-Object { Write-Host "MISSING  $_" -ForegroundColor Red }
    $extra | ForEach-Object { Write-Host "EXTRA    $_" -ForegroundColor Red }
    if ($actual.Count -eq 0) { Write-Host $output }
    throw "Analyzer verification failed: $($missing.Count) missing, $($extra.Count) unexpected."
}

Write-Host "PASS  $(@($expected).Count) diagnostics, each where expected and nowhere else." -ForegroundColor Green
exit 0
