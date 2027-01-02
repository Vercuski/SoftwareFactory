#!/usr/bin/env pwsh
#Requires -Version 7.2
<#
.SYNOPSIS
    Packages the Spec Kit presets in spec-kit/ as zip archives, then applies each one to services generated from
    its style's pinned template with --agents claude, and checks the result. No coding agent is called.
.DESCRIPTION
    For each preset spec-kit/factory-<style>, the zip goes to artifacts/spec-kit/factory-<style>.zip, with
    preset.yml at the archive root, ready for `specify preset add --from <url>`.

    Then, for each case of the style, the script generates a service (in a private template folder, so your own
    `dotnet new` templates are not touched), runs `specify init --here --integration none --script py`, installs
    the zip with `specify preset add --from`, served from 127.0.0.1, and checks:

    - Spec Kit added files under .specify/ only: AGENTS.md, CLAUDE.md, the skills and the code are unchanged.
    - The constitution template is the preset's. It names AGENTS.md as the source of truth, every AGENTS.md
      section it names exists in the generated AGENTS.md, it copies no VBB rule, and it keeps the placeholders
      the constitution command fills in.
    - The plan template keeps Spec Kit's own sections, with the Technical Context filled in for .NET 11 and the
      dotnet build and test commands.
    - The tasks template names exactly the skills the style's services can have, and each generated service's
      skills are among them.

    Every preset is packaged, but only those of registered styles are applied and checked.

    A registered style without a preset is listed and left out. The factory's own styles must each have one.

    Needs the `specify` CLI (specify-cli, pinned in CI) and a Python 3 with PyYAML, which Spec Kit's scripts use to
    compose the templates.

    Exit codes: 0 everything passed, 1 something failed.
.PARAMETER Style
    The style keys to verify. Default: all of them.
.PARAMETER Catalog
    The templates to use: a portal's catalog address or a JSON file. Default: tests/Shared/sample-styles.json.
.PARAMETER TemplateSource
    Installs a style's template from a folder instead of its pinned package, as style=folder.
.PARAMETER Version
    The version to stamp into the packaged presets, such as a release tag (a leading v is dropped). Default: the
    version in each preset.yml.
.PARAMETER Python
    The Python 3 with PyYAML that composes the templates. Default: python3, or python where python3 is missing.
#>
[CmdletBinding()]
param([string[]] $Style, [string] $Catalog, [string[]] $TemplateSource, [string] $Version, [string] $Python)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$root = Split-Path $PSScriptRoot -Parent
$presets = Join-Path $root 'spec-kit'
$out = Join-Path $root 'artifacts' 'spec-kit'
$work = Join-Path $root 'artifacts' 'verify-spec-kit'
$hive = Join-Path $work '.hive'
$logs = Join-Path $work '.logs'

if (-not (Get-Command specify -ErrorAction Ignore)) { throw 'The specify CLI is not on PATH: uv tool install specify-cli' }
if (-not $Python) { $Python = (Get-Command python3 -ErrorAction Ignore) ? 'python3' : 'python' }
& $Python -c 'import yaml' 2>$null
if ($LASTEXITCODE -ne 0) { throw "$Python cannot import yaml: Spec Kit's scripts need PyYAML to compose templates." }
$specifyVersion = ((& specify version 2>&1) -join "`n") -replace '(?s).*CLI Version\s+(\S+).*', '$1'

function Invoke-Native([string] $Log, [string] $Command, [string[]] $Arguments, [string] $In = $root) {
    Write-Host "> $Command $($Arguments -join ' ')"
    Push-Location $In
    try { & $Command @Arguments *>&1 | Tee-Object -FilePath $Log | Out-Host }
    finally { Pop-Location }
    return $LASTEXITCODE -eq 0
}

# The ## headings of a Markdown file, outside code fences.
function Get-Headings([string] $Text) {
    $fence = $false
    foreach ($line in $Text -split "`n") {
        if ($line -match '^\s{0,3}(```|~~~)') { $fence = -not $fence; continue }
        if (-not $fence -and $line -match '^##\s+(.+?)\s*$') { $Matches[1] }
    }
}

# The body of a ## section, up to the next ## heading.
function Get-Section([string] $Text, [string] $Heading) {
    $match = [regex]::Match($Text, "(?ms)^## $([regex]::Escape($Heading))\s*\n(.*?)(?=^## |\z)")
    return $match.Success ? $match.Groups[1].Value : $null
}

# Section names a template quotes, such as "Layout and layers", must be headings of the generated AGENTS.md.
function Test-QuotedSections([string] $Name, [string] $Text, [string[]] $AgentsHeadings) {
    $quoted = @([regex]::Matches($Text, '"([A-Z][A-Za-z ]+)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    $missing = @($quoted | Where-Object { $_ -notin $AgentsHeadings })
    if ($missing) { return "$Name names AGENTS.md sections that do not exist: $($missing -join ', ')" }
}

# Composes a template through Spec Kit's own resolver, as the agent commands do.
function Get-Composed([string] $Service, [string] $Name) {
    Push-Location $Service
    try { $json = & $Python .specify/scripts/python/resolve_template.py $Name --json 2>&1 }
    finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw "resolve_template.py $Name failed: $json" }
    return ((($json -join "`n") | ConvertFrom-Json).TEMPLATE_CONTENT) -replace "`r`n", "`n"
}

function Get-FileHashes([string] $Folder) {
    $table = @{}
    foreach ($file in Get-ChildItem $Folder -File -Recurse -Force) {
        $table[[IO.Path]::GetRelativePath($Folder, $file.FullName) -replace '\\', '/'] = (Get-FileHash $file.FullName).Hash
    }
    return $table
}

# Checks a service after `specify init` and `specify preset add`. Returns an error, or nothing.
function Test-SpecKitFiles([string] $Service, [hashtable] $Before, [string] $PresetFolder, [string[]] $StyleSkills) {
    $after = Get-FileHashes $Service
    $changed = @($after.Keys + $Before.Keys | Sort-Object -Unique | Where-Object {
            -not $_.StartsWith('.specify/') -and $after[$_] -ne $Before[$_]
        })
    if ($changed) { return "Spec Kit changed files outside .specify/: $($changed[0..([Math]::Min(4, $changed.Count - 1))] -join ', ')" }

    $agents = (Get-Content (Join-Path $Service 'AGENTS.md') -Raw) -replace "`r`n", "`n"
    $headings = @(Get-Headings $agents)

    # Constitution: the preset's, pointing at AGENTS.md rather than copying it.
    $constitution = Get-Composed $Service 'constitution-template'
    $own = (Get-Content (Join-Path $PresetFolder 'templates' 'constitution-template.md') -Raw) -replace "`r`n", "`n"
    if ($constitution.Trim() -ne $own.Trim()) { return 'the resolved constitution template is not the preset''s' }
    if ($constitution -notmatch 'single source of truth') { return 'the constitution does not name AGENTS.md as the source of truth' }
    $error1 = Test-QuotedSections 'the constitution' $constitution $headings
    if ($error1) { return $error1 }
    if ($constitution -match '\bVBB\d{4}\b') { return 'the constitution copies VBB rules from AGENTS.md' }
    foreach ($token in '[PROJECT_NAME]', '[CONSTITUTION_VERSION]', '[RATIFICATION_DATE]', '[LAST_AMENDED_DATE]') {
        if (-not $constitution.Contains($token)) { return "the constitution template lost the $token placeholder" }
    }

    # Plan: Spec Kit's sections, with the technical context filled in.
    $plan = Get-Composed $Service 'plan-template'
    $missingSections = @('Summary', 'Technical Context', 'Constitution Check', 'Project Structure', 'Complexity Tracking' |
        Where-Object { $_ -notin @(Get-Headings $plan) })
    if ($missingSections) { return "the plan template lost sections: $($missingSections -join ', ')" }
    $context = Get-Section $plan 'Technical Context'
    foreach ($fact in '.NET 11', '`dotnet build`', '`dotnet test`', 'AGENTS.md') {
        if (-not $context.Contains($fact)) { return "the plan's Technical Context does not mention $fact" }
    }
    if ($context -match '\*\*(Language/Version|Testing|Primary Dependencies)\*\*:[^\n]*NEEDS CLARIFICATION') {
        return "the plan's Technical Context leaves $($Matches[1]) to clarify"
    }
    $error2 = Test-QuotedSections "the plan's Technical Context" $context $headings
    if ($error2) { return $error2 }

    # Tasks: the skills are the unit of work.
    $tasks = Get-Composed $Service 'tasks-template'
    $conventions = Get-Section $tasks 'Path Conventions'
    if (-not $conventions) { return 'the tasks template has no Path Conventions section' }
    $named = @([regex]::Matches($conventions, '`((?:add|fix)-[a-z-]+)`') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    if (($named -join ' ') -ne ($StyleSkills -join ' ')) {
        return "the tasks template names skills [$($named -join ' ')], the style's services have [$($StyleSkills -join ' ')]"
    }
    $error3 = Test-QuotedSections "the tasks template" $conventions $headings
    if ($error3) { return $error3 }
    foreach ($section in 'Format: `[ID] [P?] [Story] Description`', 'Dependencies & Execution Order', 'Implementation Strategy') {
        if ($section -notin @(Get-Headings $tasks)) { return "the tasks template lost the section $section" }
    }

    $script:note = "$(@($after.Keys | Where-Object { $_.StartsWith('.specify/') }).Count) Spec Kit files; skills [$($named -join ' ')]"
}

if (-not $Catalog) { $Catalog = Join-Path $root 'tests' 'Shared' 'sample-styles.json' }
$registered = if ($Catalog -match '^https?://') { Invoke-RestMethod $Catalog } else { Get-Content $Catalog -Raw | ConvertFrom-Json }
$styles = @($registered.styles | Where-Object { -not $Style -or $_.key -in $Style })
if ($Style -and $styles.Count -eq 0) { throw "No style matches '$($Style -join ', ')'." }

$without = @($styles | Where-Object {
        $_.key -notin 'vsca', 'onion', 'eda', 'microservice' -and -not (Test-Path (Join-Path $presets "factory-$($_.key)" 'preset.yml')) })
foreach ($item in $without) { Write-Host "SKIP: style $($item.key) has no preset in spec-kit/factory-$($item.key)." }
$styles = @($styles | Where-Object { $_ -notin $without })

$sources = @{}
foreach ($pair in $TemplateSource) {
    $key, $folder = $pair -split '=', 2
    if (-not $folder -or -not (Test-Path $folder)) { throw "TemplateSource '$pair' is not style=folder." }
    $sources[$key] = (Resolve-Path $folder).Path
}

foreach ($folder in $out, $work) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
New-Item -ItemType Directory -Force $out, $logs | Out-Null
'<Project />' | Set-Content (Join-Path $work 'Directory.Build.props')
'<Project />' | Set-Content (Join-Path $work 'Directory.Build.targets')
'<Project />' | Set-Content (Join-Path $work 'Directory.Packages.props')

# Package each preset: a copy with the version stamped, zipped with preset.yml at the root.
# All of them, also for a style that is not registered at the moment: services created from it still install its preset.
foreach ($item in $styles) {
    $source = Join-Path $presets "factory-$($item.key)"
    if (-not (Test-Path (Join-Path $source 'preset.yml'))) { throw "No preset for style $($item.key) in $source." }
}
$ids = @(Get-ChildItem $presets -Directory -Filter 'factory-*' | Where-Object { Test-Path (Join-Path $_.FullName 'preset.yml') } |
    ForEach-Object Name | Where-Object { -not $Style -or ($_ -replace '^factory-', '') -in $Style })
foreach ($id in $ids) {
    $source = Join-Path $presets $id
    $stage = Join-Path $work '.stage' $id
    Copy-Item $source $stage -Recurse
    if ($Version) {
        $stamped = $Version -replace '^v', ''
        $manifest = Join-Path $stage 'preset.yml'
        (Get-Content $manifest -Raw) -replace '(?m)^(  version: )"[^"]*"', "`$1`"$stamped`"" | Set-Content $manifest -NoNewline
    }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath (Join-Path $out "$id.zip")
    Write-Host "Packaged $id.zip"
}

# Serves the zip from 127.0.0.1, as a release asset would be, for `specify preset add --from`, which takes only HTTPS
# or local HTTP URLs. One short-lived server per install.
function Install-PresetArchive([string] $Service, [string] $Log, [string] $Zip) {
    $port = Get-Random -Minimum 20000 -Maximum 40000
    $server = Start-Process $Python -ArgumentList '-m', 'http.server', $port, '--bind', '127.0.0.1', '--directory', $out `
        -PassThru -RedirectStandardOutput "$Log.http.log" -RedirectStandardError "$Log.http-error.log"
    try {
        $deadline = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 300
            $ready = $true
            try { Invoke-WebRequest "http://127.0.0.1:$port/$Zip" -Method Head -TimeoutSec 2 | Out-Null } catch { $ready = $false }
        } until ($ready -or (Get-Date) -gt $deadline)
        if (-not $ready) { return $false }
        return Invoke-Native $Log specify @('preset', 'add', '--from', "http://127.0.0.1:$port/$Zip") $Service
    }
    finally { Stop-Process -Id $server.Id -Force -ErrorAction Ignore }
}

if ($styles.Count -eq 0) {
    Write-Host 'No registered style has a preset, so the presets were packaged but NOT VERIFIED. The pull request that registers a style verifies its preset.'
    exit 0
}

$cases = foreach ($item in $styles) {
    if ($item.key -eq 'vsca') {
        [pscustomobject]@{ Key = 'vsca-claude'; Item = $item; Options = @() }
        [pscustomobject]@{ Key = 'vsca-claude-dapper-gen'; Item = $item; Options = @('--data-access', 'Dapper', '--source-generators', 'true') }
    }
    elseif ($item.key -eq 'onion') {
        [pscustomobject]@{ Key = 'onion-claude'; Item = $item; Options = @() }
        [pscustomobject]@{
            Key = 'onion-claude-dapper-console'; Item = $item
            Options = @('--data-access', 'Dapper', '--api', 'false', '--console', 'true', '--source-generators', 'true')
        }
    }
    elseif ($item.key -eq 'eda') {
        [pscustomobject]@{ Key = 'eda-claude'; Item = $item; Options = @() }
        [pscustomobject]@{
            Key = 'eda-claude-servicebus-gen'; Item = $item
            Options = @('--queue', 'AzureServiceBus', '--source-generators', 'true')
        }
    }
    elseif ($item.key -eq 'microservice') {
        [pscustomobject]@{ Key = 'microservice-claude'; Item = $item; Options = @() }
        [pscustomobject]@{
            Key = 'microservice-claude-grpc-dapper-gen'; Item = $item
            Options = @('--api', 'Grpc', '--data-access', 'Dapper', '--broker', 'Kafka', '--source-generators', 'true')
        }
    }
    else { [pscustomobject]@{ Key = "$($item.key)-claude"; Item = $item; Options = @() } }
}

# The skills a style's services can have: every skill the template ships, over all its options.
$styleSkills = @{
    vsca  = @('add-ef-migration', 'add-endpoint', 'add-feature-slice', 'fix-analyzer-findings')
    onion = @('add-ef-migration', 'add-endpoint', 'add-use-case', 'fix-analyzer-findings')
    eda   = @('add-ef-migration', 'add-event', 'add-feature-slice', 'fix-analyzer-findings')
    microservice = @('add-ef-migration', 'add-use-case', 'fix-analyzer-findings')
}

$summary = foreach ($case in $cases) {
    $item = $case.Item
    $id = "factory-$($item.key)"
    $package = $sources[$item.key] ?? "$($item.packageId)@$($item.version)"
    Write-Host "`n=== $($case.Key): $package, $id ==="
    $service = Join-Path $work $case.Key
    $status = 'FAIL'
    $script:note = $null
    $log = { param($step) Join-Path $logs "$($case.Key)-$step.log" }

    if (-not (Invoke-Native (& $log 'install') dotnet @('new', 'install', $package, '--force', '--debug:custom-hive', $hive))) {
        $detail = 'template install failed'
    }
    elseif (-not (Invoke-Native (& $log 'new') dotnet (@('new', $item.shortName, '--name', "Spec$($item.key)",
                    '--output', $service, '--agents', 'claude', '--debug:custom-hive', $hive) + $case.Options))) {
        $detail = 'dotnet new failed'
    }
    else {
        $skills = @(Get-ChildItem (Join-Path $service '.claude' 'skills') -Directory | ForEach-Object Name)
        $extra = @($skills | Where-Object { $_ -notin $styleSkills[$item.key] })
        $before = Get-FileHashes $service
        if ($extra) { $detail = "the service has skills the style does not list: $($extra -join ', ')" }
        elseif (-not (Invoke-Native (& $log 'init') specify @('init', '--here', '--integration', 'none', '--script', 'py',
                        '--non-interactive', '--force') $service)) {
            $detail = 'specify init failed'
        }
        elseif (-not (Install-PresetArchive $service (& $log 'preset') "$id.zip")) {
            $detail = 'specify preset add failed'
        }
        else {
            $detail = Test-SpecKitFiles $service $before (Join-Path $presets $id) $styleSkills[$item.key]
            if (-not $detail) { $status = 'PASS'; $detail = $script:note }
        }
    }
    [pscustomobject]@{ Case = $case.Key; Status = $status; Detail = $detail }
}

Write-Host "`n=== Summary (specify $specifyVersion) ==="
foreach ($row in $summary) { Write-Host ('{0,-5} {1,-30} {2}' -f $row.Status, $row.Case, $row.Detail) }
Write-Host "Presets: $((Get-ChildItem $out -Filter *.zip | ForEach-Object Name) -join ', ') in $out"

if ($summary.Status -contains 'FAIL') { exit 1 }
exit 0
