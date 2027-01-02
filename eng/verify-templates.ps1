#!/usr/bin/env pwsh
#Requires -Version 7.2
<#
.SYNOPSIS
    Generates services from each pinned template, with default options, with Aspire, with the shared packages,
    with both, with the source generators and analyzers, with all three, with the GitHub pipeline (--ci github),
    alone, without CodeQL (--codeql false) and with all three, and with the coding agent files (--agents), then
    builds and tests them.
.DESCRIPTION
    Without -Catalog, these are the factory's own templates, at the versions in tests/Shared/sample-styles.json. To verify
    the templates registered in your portal, pass its catalog. Everything is written to artifacts/verify,
    including a private template folder, so your own `dotnet new` templates are not touched.

    A case runs only for a style whose catalog entry has every option and value it needs, so a registered template
    without, say, --agents is verified without the --agents cases. Those are listed as SKIP. A style whose template
    has no test project passes when it builds, and the summary says so.

    Tests that need Docker and could not run, because they failed or skipped themselves, are
    reported as DOCKER and never as PASS.

    The Aspire AppHost is built but not started; the template repositories' own CI starts it.

    With --ci github, the generated pipeline must pass actionlint (on PATH, or ACTIONLINT) and call only this
    repository's reusable workflows at one release, and deploy/docker-compose.yml must pass docker compose config.
    eng/verify-deploy-compose.sh --service <folder> deploys such a service for real.

    With --agents, AGENTS.md must list exactly the VBB rules this repository's analyzers and generators define when
    the analyzers are on, and none when they are off; each skill must have name and description frontmatter;
    CLAUDE.md must import AGENTS.md; .mcp.json must start Vercuski.Factory.Mcp on the service folder. The template
    repositories' own verify-template.sh checks the rest, such as every path the files name.

    With no template registered there is nothing to verify: the script says so and succeeds.

    Exit codes: 0 everything passed, 1 something failed, 2 only Docker tests could not run.
.PARAMETER Style
    The style keys to verify. Default: all of them.
.PARAMETER Catalog
    The templates to verify: a portal's catalog, such as http://localhost:5000/templates/catalog.json, or a JSON file.
.PARAMETER TemplateSource
    Installs a style's template from a folder instead of its pinned package, as style=folder (the template
    repository's source folder), to verify template changes before they are published.
#>
[CmdletBinding()]
param([string[]] $Style, [string[]] $TemplateSource, [string] $Catalog)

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
function Test-Pipeline([string] $Output, [string[]] $Options) {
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
    # --codeql false passes codeql: false to the CI workflow; otherwise CodeQL is left on. security-events stays.
    $codeqlOff = [bool](Select-String -Path $pipeline -Pattern '^\s+codeql:\s*false' -Quiet)
    $codeqlWanted = ($Options -join ' ') -notmatch '--codeql false'
    if ($codeqlOff -eq $codeqlWanted) { return "CodeQL is $($codeqlOff ? 'off' : 'on') in the pipeline, but --codeql was $($codeqlWanted ? 'not false' : 'false')" }
    if (-not (Select-String -Path $pipeline -Pattern '^\s+security-events:\s*write' -Quiet)) { return 'the ci job lost security-events: write' }
    # An image is built on the chiseled base (container-family), whose scan does not trip over Ubuntu's tools.
    if (Select-String -Path $pipeline -Pattern '^\s+project:' -Quiet) {
        if (-not (Select-String -Path $pipeline -Pattern '^\s+container-family:\s*resolute-chiseled-extra\s*$' -Quiet)) {
            return 'the container job does not build on the chiseled image (container-family: resolute-chiseled-extra)'
        }
        $chiseled = ', chiseled image'
    }
    $compose = Join-Path $Output 'deploy' 'docker-compose.yml'
    if (-not (Test-Path $compose)) { return "pipeline pins $refs; no deploy/docker-compose.yml" }
    $envFile = Join-Path $Output 'deploy' '.env.verify'
    # What the pipeline and DEPLOY_ENV_FILE would add: the images, the database password, the Azure Service Bus connection
    # string an eda service with --queue AzureServiceBus needs (the RabbitMQ one runs its broker in the compose file), and
    # the broker password of a microservice.
    "API_IMAGE=ghcr.io/acme/verify:sha-0`nGATEWAY_IMAGE=ghcr.io/acme/verify-gateway:sha-0`nDB_PASSWORD=Verify-only-1x`n" +
        "QUEUE_CONNECTION=Endpoint=sb://verify.servicebus.windows.net/`nBROKER_PASSWORD=Verify-only-1x" |
        Set-Content $envFile
    # -Force: on Linux a dot-file counts as hidden, and Remove-Item refuses hidden items without it.
    try {
        $config = & docker compose --env-file $envFile -f $compose config --quiet 2>&1
        $ok = $LASTEXITCODE -eq 0
    } finally { Remove-Item $envFile -Force }
    if (-not $ok) { return "docker compose config: $($config | Select-Object -First 2)" }
    $script:pipelineNote = "pipeline pins $refs, CodeQL $($codeqlOff ? 'off' : 'on')$chiseled, compose file valid"
}

# The VBB rule IDs this repository's analyzers and generators define: the agent files must list exactly these.
$ruleIds = @(Get-ChildItem (Join-Path $root 'src' 'BuildingBlocks') -Recurse -Include 'Rules.cs', 'Descriptors.cs' |
    Select-String -Pattern '"(VBB\d{4})"' -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } |
    Sort-Object -Unique)

# Checks the coding agent files that --agents generates. Returns an error, or nothing.
function Test-AgentFiles([string] $Output, [string[]] $Options) {
    $agents = Join-Path $Output 'AGENTS.md'
    if (-not (Test-Path $agents)) { return 'no AGENTS.md' }
    $analyzersOn = $Options -contains '--source-generators'
    $listed = @([regex]::Matches((Get-Content $agents -Raw), '\bVBB\d{4}\b') | ForEach-Object Value | Sort-Object -Unique)
    $expected = $analyzersOn ? $ruleIds : @()
    if (($listed -join ' ') -ne ($expected -join ' ')) {
        return "AGENTS.md lists rules [$($listed -join ' ')], expected [$($expected -join ' ')]"
    }
    $server = (Get-Content (Join-Path $Output '.mcp.json') -Raw | ConvertFrom-Json).mcpServers.factory
    $workspace = $server.args.IndexOf('--workspace')
    if ($server.args -notcontains 'Vercuski.Factory.Mcp' -or $workspace -lt 0 -or $server.args[$workspace + 1] -ne '.') {
        return '.mcp.json does not start Vercuski.Factory.Mcp with --workspace .'
    }
    $skills = @(Get-ChildItem (Join-Path $Output '.claude' 'skills') -Filter SKILL.md -Recurse -ErrorAction Ignore)
    $claude = Join-Path $Output 'CLAUDE.md'
    if ($Options -contains 'claude') {
        if (-not (Test-Path $claude) -or (Get-Content $claude) -notcontains '@AGENTS.md') { return 'CLAUDE.md does not import @AGENTS.md' }
        if ($skills.Count -eq 0) { return 'no skills in .claude/skills' }
    }
    elseif ((Test-Path $claude) -or $skills.Count -gt 0) { return 'Claude Code files generated without --agents claude' }
    foreach ($skill in $skills) {
        $text = (Get-Content $skill.FullName -Raw) -replace "`r`n", "`n"
        if ($text -notmatch "\A---\nname: ([a-z0-9-]+)\ndescription: (.{40,1024})\n---\n" -or $Matches[1] -ne $skill.Directory.Name) {
            return "$($skill.Directory.Name)/SKILL.md has no valid name and description frontmatter"
        }
    }
    $leaks = @(Get-ChildItem $Output -Include AGENTS.md, CLAUDE.md, SKILL.md, .mcp.json -Recurse -Force |
        Select-String -Pattern '\.\./|src/Factory|agents/(vsca|onion|eda|microservice)|<Service>|<!--#')
    if ($leaks) { return "agent files refer to the factory or keep template markers: $($leaks[0])" }
    $script:agentsNote = "agent files: $($skills.Count) skills, $($listed.Count) rules"
}

if (-not $Catalog) { $Catalog = Join-Path $root 'tests' 'Shared' 'sample-styles.json' }
$registered = if ($Catalog -match '^https?://') { Invoke-RestMethod $Catalog } else { Get-Content $Catalog -Raw | ConvertFrom-Json }
$styles = @($registered.styles | Where-Object { -not $Style -or $_.key -in $Style })
if (-not $Style -and $styles.Count -eq 0) {
    Write-Host "$Catalog has no template, so NOTHING WAS VERIFIED."
    exit 0
}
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

# Whether the style has every option and value of a case, by its catalog entry.
function Test-CaseOptions([object] $Item, [string[]] $Options) {
    for ($i = 0; $i -lt $Options.Count; $i += 2) {
        $option = @($Item.options | Where-Object { $_.name -eq $Options[$i] })
        if ($option.Count -eq 0 -or $Options[$i + 1] -notin ($option[0].values -split '\|')) { return $false }
    }
    return $true
}

$allCases = foreach ($item in $styles) {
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
    [pscustomobject]@{ Key = "$($item.key)-ci-no-codeql"; Item = $item; Options = @('--ci', 'github', '--codeql', 'false') }
    [pscustomobject]@{
        Key = "$($item.key)-ci-gen-shared-aspire"; Item = $item
        Options = @('--ci', 'github', '--source-generators', 'true', '--shared-packages', 'true', '--aspire', 'true')
    }
    [pscustomobject]@{ Key = "$($item.key)-agents"; Item = $item; Options = @('--agents', 'generic') }
    [pscustomobject]@{
        Key = "$($item.key)-agents-claude-gen-ci"; Item = $item
        Options = @('--agents', 'claude', '--source-generators', 'true', '--ci', 'github')
    }
    # The queue and database choices only the Event-Driven template has.
    if ($item.key -eq 'eda') {
        [pscustomobject]@{
            Key = 'eda-servicebus-postgresql'; Item = $item; Options = @('--queue', 'AzureServiceBus', '--database', 'PostgreSql')
        }
        [pscustomobject]@{ Key = 'eda-mysql-aspire'; Item = $item; Options = @('--database', 'MySql', '--aspire', 'true') }
        [pscustomobject]@{
            Key = 'eda-ci-servicebus-mysql'; Item = $item
            Options = @('--ci', 'github', '--queue', 'AzureServiceBus', '--database', 'MySql')
        }
    }
    # A few of the microservice's many choices. Its repository checks every pair of them each night.
    if ($item.key -eq 'microservice') {
        [pscustomobject]@{
            Key = 'microservice-grpc-postgresql-kafka'; Item = $item
            Options = @('--api', 'Grpc', '--database', 'PostgreSql', '--broker', 'Kafka')
        }
        [pscustomobject]@{
            Key = 'microservice-graphql-mongodb-aspire'; Item = $item
            Options = @('--api', 'GraphQl', '--database', 'MongoDb', '--aspire', 'true')
        }
        [pscustomobject]@{
            Key = 'microservice-ci-rabbitmq-gateway'; Item = $item
            Options = @('--ci', 'github', '--broker', 'RabbitMq', '--gateway', 'Yarp')
        }
    }
}

$cases = @($allCases | Where-Object { Test-CaseOptions $_.Item $_.Options })
$skipped = @($allCases | Where-Object { -not (Test-CaseOptions $_.Item $_.Options) })

# The factory's own templates have every option, so a case of theirs that would be skipped is a mistake in the catalog.
$lost = @($skipped | Where-Object { $_.Item.key -in 'vsca', 'onion', 'eda', 'microservice' })
if ($lost) { throw "The catalog lacks options these cases need: $(($lost | ForEach-Object Key) -join ', ')." }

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
        elseif ($tests.Passed -eq 0) {
            $testProjects = @(Get-ChildItem $output -Filter *.csproj -Recurse | Select-String -Pattern 'Microsoft.NET.Test.Sdk' -List)
            if ($testProjects) { $detail += '; no tests ran' }
            else { $status = 'PASS'; $detail = 'builds; the template has no test project' }
        }
        else { $status = 'PASS' }

        if ($case.Options -contains '--ci') {
            $script:pipelineNote = $null
            $pipelineError = Test-Pipeline $output $case.Options
            if ($pipelineError) { $status = 'FAIL'; $detail += "; $pipelineError" }
            else { $detail += "; $script:pipelineNote" }
        }

        if ($case.Options -contains '--agents') {
            $script:agentsNote = $null
            $agentsError = Test-AgentFiles $output $case.Options
            if ($agentsError) { $status = 'FAIL'; $detail += "; $agentsError" }
            else { $detail += "; $script:agentsNote" }
        }
    }

    [pscustomobject]@{
        Case = $case.Key; Version = $version; Status = $status; Detail = $detail; NotPassed = $tests.NotPassed
    }
}

Write-Host "`n=== Summary ==="
foreach ($row in $summary) {
    Write-Host ('{0,-7} {1,-30} {2,-8} {3}' -f $row.Status, $row.Case, $row.Version, $row.Detail)
    foreach ($test in $row.NotPassed) {
        $kind = $test.Docker ? 'docker' : $test.Skipped ? 'skipped' : 'failed'
        Write-Host "          [$kind] $($test.Name): $($test.Reason)"
    }
}

foreach ($case in $skipped) {
    Write-Host ('{0,-7} {1,-30} {2,-8} {3}' -f 'SKIP', $case.Key, $case.Item.version, "the template has no $($case.Options -join ' ')")
}

if ($summary.Status -contains 'FAIL') { exit 1 }
if ($summary.Status -contains 'DOCKER') { exit 2 }
exit 0
