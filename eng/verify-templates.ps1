#!/usr/bin/env pwsh
#Requires -Version 7.2
<#
.SYNOPSIS
    Generates services from each pinned template, with default options, with Aspire, with the shared packages,
    with both, with the source generators and analyzers, with all three, and with the GitHub pipeline (--ci github),
    alone and with all three, then builds and tests them.
.DESCRIPTION
    Versions come from src/Factory.Cli/templates.json. Everything is written to artifacts/verify,
    including a private template folder, so your own `dotnet new` templates are not touched.

    Tests that need Docker and could not run, because they failed or skipped themselves, are
    reported as DOCKER and never as PASS.

    The Aspire AppHost is built but not started; the template repositories' own CI starts it.

    With --ci github, the generated pipeline must pass actionlint (on PATH, or ACTIONLINT) and call only this
    repository's reusable workflows at one release, and deploy/docker-compose.yml must pass docker compose config.
    eng/verify-deploy-compose.sh --service <folder> deploys such a service for real.

    Exit codes: 0 everything passed, 1 something failed, 2 only Docker tests could not run.
.PARAMETER Style
    The style keys to verify. Default: all of them.
.PARAMETER TemplateSource
    Installs a style's template from a folder instead of its pinned package, as style=folder (the template
    repository's source folder), to verify template changes before they are published.
#>
[CmdletBinding()]
param([string[]] $Style, [string[]] $TemplateSource)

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

$sources = @{}
foreach ($entry in $TemplateSource) {
    $key, $folder = $entry -split '=', 2
    if (-not $folder -or -not (Test-Path (Join-Path $folder '.template.config'))) {
        throw "TemplateSource '$entry' is not style=<folder with .template.config>."
    }
    $sources[$key] = (Resolve-Path $folder).Path
}

# Checks the GitHub pipeline and compose file that --ci github generates. Returns an error, or nothing.
function Test-Pipeline([string] $Output) {
    $pipeline = Join-Path $Output '.github' 'workflows' 'pipeline.yml'
    if (-not (Test-Path $pipeline)) { return 'no .github/workflows/pipeline.yml' }
    $actionlint = $env:ACTIONLINT ? $env:ACTIONLINT : 'actionlint'
    if (-not (Get-Command $actionlint -ErrorAction Ignore)) { return 'actionlint not found (put it on PATH or set ACTIONLINT)' }
    Push-Location $Output
    try { $lint = & $actionlint '.github/workflows/pipeline.yml' 2>&1 } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { return "actionlint: $($lint | Select-Object -First 3)" }
    $uses = @(Select-String -Path $pipeline -Pattern '^\s*uses:\s*(\S+)' | ForEach-Object { $_.Matches[0].Groups[1].Value })
    $foreign = @($uses | Where-Object { $_ -notmatch '^Vercuski/SoftwareFactory/\.github/workflows/(dotnet-ci|container|deploy-compose)\.yml@' })
    if ($foreign) { return "the pipeline calls $($foreign -join ', ')" }
    $refs = @($uses | ForEach-Object { ($_ -split '@')[1] } | Sort-Object -Unique)
    if ($refs.Count -ne 1) { return "the pipeline pins $($refs.Count) factory releases" }
    $compose = Join-Path $Output 'deploy' 'docker-compose.yml'
    if (-not (Test-Path $compose)) { return "pipeline pins $refs; no deploy/docker-compose.yml" }
    $envFile = Join-Path $Output 'deploy' '.env.verify'
    "API_IMAGE=ghcr.io/acme/verify:sha-0`nDB_PASSWORD=Verify-only-1x" | Set-Content $envFile
    try {
        $config = & docker compose --env-file $envFile -f $compose config --quiet 2>&1
        $ok = $LASTEXITCODE -eq 0
    }
    finally {
        # -Force, because on Linux and macOS a file whose name starts with a dot is hidden.
        Remove-Item $envFile -Force
    }
    if (-not $ok) { return "docker compose config: $($config | Select-Object -First 2)" }
    $script:pipelineNote = "pipeline pins $refs, compose file valid"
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
    [pscustomobject]@{ Key = "$($item.key)-ci"; Item = $item; Options = @('--ci', 'github') }
    [pscustomobject]@{
        Key = "$($item.key)-ci-gen-shared-aspire"; Item = $item
        Options = @('--ci', 'github', '--source-generators', 'true', '--shared-packages', 'true', '--aspire', 'true')
    }
}

$summary = foreach ($case in $cases) {
    $item = $case.Item
    $package = $sources[$item.key] ?? "$($item.packageId)@$($item.version)"
    $version = $sources[$item.key] ? 'local' : $item.version
    Write-Host "`n=== $($case.Key): $package ==="
    $output = Join-Path $verify $case.Key
    $results = Join-Path $logs "$($case.Key)-results"
    $name = 'Verify' + $item.key.Substring(0, 1).ToUpperInvariant() + $item.key.Substring(1)
    $tests = [pscustomobject]@{ Passed = 0; NotPassed = @() }
    $status = 'FAIL'
    $detail = ''

    # --force, because the later cases of a style find the template already installed.
    if (-not (Invoke-Step (Join-Path $logs "$($case.Key)-install.log") @(
                'new', 'install', $package, '--force', '--debug:custom-hive', $hive))) {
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

        if ($case.Options -contains '--ci') {
            $script:pipelineNote = $null
            $pipelineError = Test-Pipeline $output
            if ($pipelineError) { $status = 'FAIL'; $detail += "; $pipelineError" }
            else { $detail += "; $script:pipelineNote" }
        }
    }

    [pscustomobject]@{
        Case = $case.Key; Version = $version; Status = $status; Detail = $detail; NotPassed = $tests.NotPassed
    }
}

Write-Host "`n=== Summary ==="
foreach ($row in $summary) {
    Write-Host ('{0,-7} {1,-27} {2,-8} {3}' -f $row.Status, $row.Case, $row.Version, $row.Detail)
    foreach ($test in $row.NotPassed) {
        $kind = $test.Docker ? 'docker' : $test.Skipped ? 'skipped' : 'failed'
        Write-Host "          [$kind] $($test.Name): $($test.Reason)"
    }
}

if ($summary.Status -contains 'FAIL') { exit 1 }
if ($summary.Status -contains 'DOCKER') { exit 2 }
exit 0
