#!/usr/bin/env pwsh
#Requires -Version 7.2
<#
.SYNOPSIS
    Generates services from each pinned template, with default options, with Aspire, with the shared packages,
    with both, with the source generators and analyzers, and with all three, then builds and tests them.
.DESCRIPTION
    Versions come from src/Factory.Cli/templates.json. Everything is written to artifacts/verify,
    including a private template folder, so your own `dotnet new` templates are not touched.

    Tests that need Docker and could not run, because they failed or skipped themselves, are
    reported as DOCKER and never as PASS.

    The Aspire AppHost is built but not started; the template repositories' own CI starts it.

    Exit codes: 0 everything passed, 1 something failed, 2 only Docker tests could not run.
.PARAMETER Style
    The style keys to verify. Default: all of them.
#>
[CmdletBinding()]
param([string[]] $Style)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$root = Split-Path $PSScriptRoot -Parent
$verify = Join-Path $root 'artifacts' 'verify'
$hive = Join-Path $verify '.hive'
$logs = Join-Path $verify '.logs'

function Invoke-Step([string] $Log, [string[]] $Arguments) {
    Write-Host "> dotnet $($Arguments -join ' ')"
    & dotnet @Arguments 2>&1 | Tee-Object -FilePath $Log | Out-Host
    return $LASTEXITCODE -eq 0
}

# Reads the .trx files: how many tests passed, and which did not, with the first line of the reason.
function Read-TestResults([string] $Folder) {
    $passed = 0
    $notPassed = foreach ($file in Get-ChildItem $Folder -Filter *.trx -Recurse -ErrorAction Ignore) {
        $trx = [xml](Get-Content $file.FullName -Raw)
        foreach ($result in $trx.SelectNodes("//*[local-name()='UnitTestResult']")) {
            if ($result.outcome -eq 'Passed') { $passed++; continue }
            $reason = @($result.SelectNodes(".//*[local-name()='Message' or local-name()='StdOut']") |
                ForEach-Object InnerText) -join "`n"
            [pscustomobject]@{
                Name    = $result.testName
                Skipped = $result.outcome -ne 'Failed'
                Docker  = $reason -match 'Docker'
                Reason  = ($reason.Trim() -split "`r?`n")[0]
            }
        }
    }
    return [pscustomobject]@{ Passed = $passed; NotPassed = @($notPassed) }
}

$catalog = Get-Content (Join-Path $root 'src' 'Factory.Cli' 'templates.json') -Raw | ConvertFrom-Json
$styles = @($catalog.styles | Where-Object { -not $Style -or $_.key -in $Style })
if ($styles.Count -eq 0) { throw "No style matches '$($Style -join ', ')'." }

& docker info --format '{{.ServerVersion}}' *> $null
$dockerRunning = $?
Write-Host "Docker: $($dockerRunning ? 'running' : 'NOT AVAILABLE, tests that need it cannot run')"

if (Test-Path $verify) { Remove-Item $verify -Recurse -Force }
New-Item -ItemType Directory -Force $verify, $logs | Out-Null

# Generated solutions must not inherit this repository's build settings from the parent folders.
'<Project />' | Set-Content (Join-Path $verify 'Directory.Build.props')
'<Project />' | Set-Content (Join-Path $verify 'Directory.Build.targets')
'<Project />' | Set-Content (Join-Path $verify 'Directory.Packages.props')
'root = true' | Set-Content (Join-Path $verify '.editorconfig')

$cases = foreach ($item in $styles) {
    [pscustomobject]@{ Key = $item.key; Item = $item; Options = @() }
    [pscustomobject]@{ Key = "$($item.key)-aspire"; Item = $item; Options = @('--aspire', 'true') }
    [pscustomobject]@{ Key = "$($item.key)-shared"; Item = $item; Options = @('--shared-packages', 'true') }
    [pscustomobject]@{
        Key = "$($item.key)-shared-aspire"; Item = $item; Options = @('--shared-packages', 'true', '--aspire', 'true')
    }
    [pscustomobject]@{ Key = "$($item.key)-gen"; Item = $item; Options = @('--source-generators', 'true') }
    [pscustomobject]@{
        Key = "$($item.key)-gen-shared-aspire"; Item = $item
        Options = @('--source-generators', 'true', '--shared-packages', 'true', '--aspire', 'true')
    }
}

$summary = foreach ($case in $cases) {
    $item = $case.Item
    Write-Host "`n=== $($case.Key): $($item.packageId) $($item.version) ==="
    $output = Join-Path $verify $case.Key
    $results = Join-Path $logs "$($case.Key)-results"
    $name = 'Verify' + $item.key.Substring(0, 1).ToUpperInvariant() + $item.key.Substring(1)
    $tests = [pscustomobject]@{ Passed = 0; NotPassed = @() }
    $status = 'FAIL'
    $detail = ''

    # --force, because the later cases of a style find the template already installed.
    if (-not (Invoke-Step (Join-Path $logs "$($case.Key)-install.log") @(
                'new', 'install', "$($item.packageId)@$($item.version)", '--force', '--debug:custom-hive', $hive))) {
        $detail = 'template install failed'
    }
    elseif (-not (Invoke-Step (Join-Path $logs "$($case.Key)-new.log") (@(
                'new', $item.shortName, '--name', $name, '--output', $output, '--debug:custom-hive', $hive) + $case.Options))) {
        $detail = 'dotnet new failed'
    }
    elseif (-not (Invoke-Step (Join-Path $logs "$($case.Key)-build.log") @('build', $output, '-nologo'))) {
        $detail = 'build failed'
    }
    else {
        $testsOk = Invoke-Step (Join-Path $logs "$($case.Key)-test.log") @(
            'test', $output, '--no-build', '--logger', 'trx', '--results-directory', $results)
        $tests = Read-TestResults $results
        $docker = @($tests.NotPassed | Where-Object Docker)
        $failed = @($tests.NotPassed | Where-Object { -not $_.Docker -and -not $_.Skipped })
        $detail = "$($tests.Passed) passed, $($failed.Count) failed, $($docker.Count) not run (Docker), " +
            "$($tests.NotPassed.Count - $docker.Count - $failed.Count) skipped"

        if ($failed.Count -gt 0) { $status = 'FAIL' }
        elseif ($docker.Count -gt 0) { $status = 'DOCKER' }
        elseif (-not $testsOk) { $detail += '; dotnet test failed' }
        elseif ($tests.Passed -eq 0) { $detail += '; no tests ran' }
        else { $status = 'PASS' }
    }

    [pscustomobject]@{
        Case = $case.Key; Version = $item.version; Status = $status; Detail = $detail; NotPassed = $tests.NotPassed
    }
}

Write-Host "`n=== Summary ==="
foreach ($row in $summary) {
    Write-Host ('{0,-7} {1,-23} {2,-8} {3}' -f $row.Status, $row.Case, $row.Version, $row.Detail)
    foreach ($test in $row.NotPassed) {
        $kind = $test.Docker ? 'docker' : $test.Skipped ? 'skipped' : 'failed'
        Write-Host "          [$kind] $($test.Name): $($test.Reason)"
    }
}

if ($summary.Status -contains 'FAIL') { exit 1 }
if ($summary.Status -contains 'DOCKER') { exit 2 }
exit 0
