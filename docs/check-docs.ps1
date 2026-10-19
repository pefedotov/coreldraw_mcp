<#
.SYNOPSIS
  Checks that the documentation is internally consistent.

.DESCRIPTION
  Read-only. Fails when the two READMEs drift apart, when a relative link or anchor points at
  nothing, when a tool count is hard-coded in prose, when the log location is described in a
  way that contradicts the code, or when the generated tool catalogue in the skills has fallen
  behind the registry (tools-list.json and tool-catalog.md).

  Run it from anywhere:
    .\docs\check-docs.ps1
    .\docs\check-docs.ps1 -Verbose
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$utf8 = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent $PSScriptRoot
$readmeEn = Join-Path $repoRoot 'README.md'
$readmeRu = Join-Path $repoRoot 'README.ru.md'
$toolbox = Join-Path $repoRoot 'docs\tools.md'

$problems = New-Object System.Collections.Generic.List[string]

function Read-Lines([string]$path) {
    if (-not (Test-Path $path)) { throw "Missing file: $path" }
    $text = [System.IO.File]::ReadAllText($path, $utf8)
    # Drop HTML comments first: they hold notes and placeholders, not links.
    $text = [regex]::Replace($text, '(?s)<!--.*?-->', '')
    return $text -split "`r?`n"
}

function Get-Headings([string[]]$lines) {
    $result = New-Object System.Collections.Generic.List[object]
    foreach ($line in $lines) {
        if ($line -match '^(#{1,6})\s+(.*)$') {
            $result.Add([pscustomobject]@{ Level = $Matches[1].Length; Text = $Matches[2].Trim() })
        }
    }
    return $result
}

# GitHub's heading anchor: lowercase, drop everything that is not a letter, digit, space,
# hyphen or underscore (Cyrillic included), then join words with a single hyphen.
function ConvertTo-Anchor([string]$text) {
    $slug = $text.ToLowerInvariant()
    $slug = $slug -replace '`', ''
    $slug = $slug -replace '[^\p{L}\p{Nd} _-]', ''
    $slug = $slug.Trim()
    $slug = $slug -replace '\s+', '-'
    return $slug
}

function Get-Links([string[]]$lines) {
    $links = New-Object System.Collections.Generic.List[string]
    foreach ($line in $lines) {
        foreach ($match in [regex]::Matches($line, '!?\[[^\]]*\]\(([^)\s]+)\)')) {
            $links.Add($match.Groups[1].Value)
        }
    }
    return $links
}

function Test-External([string]$target) {
    return $target -match '^(https?:|mailto:|#)' -or $target.StartsWith('../../')
}

# Links whose text is translated along with the heading cannot be compared between the two
# READMEs: an in-page anchor is '#tools' in English and '#инструменты' in Russian, and the
# language switch points at each other. Structural parity is enforced by the heading comparison
# above; here only the "same set of files is referenced" part matters.
function Get-ParallelLink([string]$target) {
    if ($target -match '^#') { return '<in-page anchor>' }
    if ($target -eq 'README.md' -or $target -eq 'README.ru.md') { return '<other-language README>' }
    return $target
}

# Tool names as the code registers them. One place, because three checks need the same list.
function Get-RegisteredTools {
    $tools = New-Object System.Collections.Generic.List[string]
    $sources = Get-ChildItem -Path (Join-Path $repoRoot 'src\CorelMcpAddon\Tools') -File -Filter *.cs -ErrorAction SilentlyContinue
    foreach ($source in $sources) {
        $code = [System.IO.File]::ReadAllText($source.FullName, $utf8)
        foreach ($match in [regex]::Matches($code, 'registry\.Define\(\s*"([a-z_0-9]+)"')) {
            $name = $match.Groups[1].Value
            if (-not $tools.Contains($name)) { $tools.Add($name) }
        }
    }
    return $tools
}

# --- 1. The two READMEs must stay structurally parallel -------------------------------------
$en = Read-Lines $readmeEn
$ru = Read-Lines $readmeRu
$enHeadings = Get-Headings $en
$ruHeadings = Get-Headings $ru

if ($enHeadings.Count -ne $ruHeadings.Count) {
    $problems.Add("README.md has $($enHeadings.Count) headings, README.ru.md has $($ruHeadings.Count).")
}
else {
    for ($i = 0; $i -lt $enHeadings.Count; $i++) {
        if ($enHeadings[$i].Level -ne $ruHeadings[$i].Level) {
            $problems.Add("Heading $($i + 1) differs in level: '$($enHeadings[$i].Text)' vs '$($ruHeadings[$i].Text)'.")
        }
    }
}

$enLinks = @(Get-Links $en | ForEach-Object { Get-ParallelLink $_ })
$ruLinks = @(Get-Links $ru | ForEach-Object { Get-ParallelLink $_ })
$missingInRu = $enLinks | Where-Object { $ruLinks -notcontains $_ }
$missingInEn = $ruLinks | Where-Object { $enLinks -notcontains $_ }
foreach ($link in ($missingInRu | Select-Object -Unique)) { $problems.Add("Link only in README.md: $link") }
foreach ($link in ($missingInEn | Select-Object -Unique)) { $problems.Add("Link only in README.ru.md: $link") }

# --- 2. Every relative link and anchor must resolve ----------------------------------------
$markdownFiles = @(Get-ChildItem -Path $repoRoot -Recurse -File -Filter *.md |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj|node_modules|dist|\.git|\.mimocode)[\\/]' })

foreach ($file in $markdownFiles) {
    $relativeDir = Split-Path -Parent $file.FullName
    $isReadme = $file.Name -eq 'README.md' -or $file.Name -eq 'README.ru.md'
    $lines = Read-Lines $file.FullName
    $headings = Get-Headings $lines
    $anchors = @($headings | ForEach-Object { ConvertTo-Anchor $_.Text })

    foreach ($raw in (Get-Links $lines)) {
        $target = $raw
        if (Test-External $target) {
            if ($target -match '^#(.+)$') {
                if ($anchors -notcontains $Matches[1]) {
                    $problems.Add("$($file.Name): anchor '$raw' has no matching heading.")
                }
            }
            continue
        }

        $path = $target
        $anchor = $null
        if ($target.Contains('#')) {
            $path = $target.Substring(0, $target.IndexOf('#'))
            $anchor = $target.Substring($target.IndexOf('#') + 1)
        }

        if (-not $path) { continue }
        $resolved = [System.IO.Path]::GetFullPath((Join-Path $relativeDir $path))
        if (-not (Test-Path $resolved)) {
            if (-not $isReadme -or $true) { $problems.Add("$($file.Name): '$target' points at a missing file.") }
            continue
        }

        if ($anchor -and $resolved.EndsWith('.md')) {
            $targetLines = [System.IO.File]::ReadAllLines($resolved, $utf8)
            $targetAnchors = @((Get-Headings $targetLines) | ForEach-Object { ConvertTo-Anchor $_.Text })
            if ($targetAnchors -notcontains $anchor) {
                $problems.Add("$($file.Name): '$target' - no heading in $(Split-Path -Leaf $resolved) produces '$anchor'.")
            }
        }
    }
}

# --- 3. No hard-coded tool count in prose --------------------------------------------------
# `tools/list` and `server_status` are the source of truth; a number in the text is a lie that
# nobody updates. The one number allowed is the [~] count, and it must match docs/tools.md.
$toolCountPatterns = @(
    '(?<!\d)(?<!\d )\b\d{2,3}\s+tools\b',
    '\b\d{2,3}\s+инструмент'
)

$toolboxLines = Read-Lines $toolbox
$notReachable = @($toolboxLines | Where-Object { $_ -match '^- `\[~\]` \*\*' }).Count

foreach ($pair in @(@{ Name = 'README.md'; Lines = $en }, @{ Name = 'README.ru.md'; Lines = $ru })) {
    for ($i = 0; $i -lt $pair.Lines.Count; $i++) {
        $line = $pair.Lines[$i]
        foreach ($pattern in $toolCountPatterns) {
            foreach ($match in [regex]::Matches($line, $pattern)) {
                $number = [int]([regex]::Match($match.Value, '\d+').Value)
                if ($number -eq $notReachable) { continue }
                $problems.Add("$($pair.Name):$($i + 1) hard-codes a tool count: '$($match.Value)'.")
            }
        }
    }
}

# The [~] count itself must be the real one.
$claims = @()
foreach ($pair in @(@{ Name = 'README.md'; Lines = $en }, @{ Name = 'README.ru.md'; Lines = $ru })) {
    for ($i = 0; $i -lt $pair.Lines.Count; $i++) {
        foreach ($match in [regex]::Matches($pair.Lines[$i], '(?<!\d)(\d{1,3})\s+(?:toolbox items|(?:пункта|инструмента) тулбокса)')) {
            $claims += [pscustomobject]@{ Where = "$($pair.Name):$($i + 1)"; Number = [int]$match.Groups[1].Value }
        }
    }
}
foreach ($claim in $claims) {
    if ($claim.Number -ne $notReachable) {
        $problems.Add("$($claim.Where) says $($claim.Number) toolbox items are unreachable, docs/tools.md has $notReachable.")
    }
}

# --- 4. The log location must be described as primary plus fallback ------------------------
foreach ($pair in @(@{ Name = 'README.md'; Lines = $en }, @{ Name = 'README.ru.md'; Lines = $ru })) {
    for ($i = 0; $i -lt $pair.Lines.Count; $i++) {
        if ($pair.Lines[$i] -match '%LOCALAPPDATA%\\CorelMcp\\corelmcp\.log') {
            if ($pair.Lines[$i] -notmatch 'fallback|запасн') {
                $problems.Add("$($pair.Name):$($i + 1) presents the LOCALAPPDATA log as the primary location; it is the fallback.")
            }
        }
    }
}

# --- 5. Every registered tool must be described in the agent skills ------------------------
# The skills are what a client's model reads; a tool that no skill mentions is a tool the agent
# will not use (or will misuse). Adding a tool means touching the registry, and this check catches
# the case where the skill reference was forgotten.
$registered = @(Get-RegisteredTools)
if ($registered.Count -eq 0) {
    $problems.Add("No tool registrations found under src\CorelMcpAddon\Tools: the coverage checks cannot run.")
}

$skillFiles = @(Get-ChildItem -Path (Join-Path $repoRoot 'skills') -Recurse -File -Filter *.md -ErrorAction SilentlyContinue)
if ($skillFiles.Count -eq 0) {
    $problems.Add("skills/ is missing or empty: no markdown files found under $repoRoot\skills.")
}
else {
    $skillText = ($skillFiles | ForEach-Object { [System.IO.File]::ReadAllText($_.FullName, $utf8) }) -join "`n"
    foreach ($name in $registered) {
        if ($skillText -notmatch ('(?<![a-z_])' + [regex]::Escape($name) + '(?![a-z_])')) {
            $problems.Add("Tool '$name' is registered but no file under skills/ mentions it.")
        }
    }
}

# --- 6. Every tool cited in docs/tools.md must exist ----------------------------------------
# The checklist names a tool next to every toolbox item it can drive. A renamed or deleted tool
# leaves a name behind that reads like documentation and is not: the reverse of check 5.
# Only snake_case identifiers are compared, because the same file quotes argument values in
# backticks as well ("bezier", "gamma", "type").
$toolboxLines = Read-Lines $toolbox
$cited = New-Object System.Collections.Generic.List[string]
foreach ($line in $toolboxLines) {
    foreach ($match in [regex]::Matches($line, '`([a-z][a-z0-9]*_[a-z0-9_]+)`')) {
        if (-not $cited.Contains($match.Groups[1].Value)) { $cited.Add($match.Groups[1].Value) }
    }
}
foreach ($name in $cited) {
    if ($registered -notcontains $name) {
        $problems.Add("docs/tools.md cites '$name', which is not a registered tool.")
    }
}

# --- 7. Every config.json field must be in the configuration table -------------------------
# The table in docs/client-config.md is what a user edits. A field that exists in the shipped
# config.json and is missing from the table is a feature nobody finds (DisabledTools was that
# field once). The default is compared too, so a changed default cannot leave a stale table behind.
$configPath = Join-Path $repoRoot 'src\CorelMcpAddon\config.json'
$configDoc = Join-Path $repoRoot 'docs\client-config.md'
if (-not (Test-Path $configPath)) {
    $problems.Add("Missing src\CorelMcpAddon\config.json: the configuration table cannot be checked.")
}
elseif (-not (Test-Path $configDoc)) {
    $problems.Add("Missing docs\client-config.md: the configuration table cannot be checked.")
}
else {
    $shippedConfig = [System.IO.File]::ReadAllText($configPath, $utf8) | ConvertFrom-Json
    $configLines = Read-Lines $configDoc
    foreach ($field in $shippedConfig.PSObject.Properties) {
        $rowPattern = '\|\s*`' + [regex]::Escape($field.Name) + '`\s*\|'
        $row = $configLines | Where-Object { $_ -match $rowPattern } | Select-Object -First 1
        if (-not $row) {
            $problems.Add("config.json has '$($field.Name)', but docs/client-config.md documents no such field.")
            continue
        }
        $default = [string]$field.Value
        if ($field.Value -is [bool]) { $default = $default.ToLowerInvariant() }
        if ($default.Length -eq 0) { $default = '""' }
        if ($row -notmatch [regex]::Escape($default)) {
            $problems.Add("docs/client-config.md documents '$($field.Name)' without its default '$default'.")
        }
    }
}

# --- 8. The version in version.txt must have a CHANGELOG section ---------------------------
# The package version is bumped by the build script; the changelog is written by hand, and that is
# exactly the pair that drifts - 1.0.34 and 1.0.35 shipped with no entry at all.
$versionPath = Join-Path $repoRoot 'installer\version.txt'
$changelogPath = Join-Path $repoRoot 'CHANGELOG.md'
if (Test-Path $versionPath) {
    $version = @(Read-Lines $versionPath)[0].Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') {
        $problems.Add("installer/version.txt does not start with an x.y.z version (got '$version').")
    }
    elseif (-not (Test-Path $changelogPath)) {
        $problems.Add("Missing CHANGELOG.md: the released version cannot be checked.")
    }
    else {
        $changelogLines = Read-Lines $changelogPath
        $sectionPattern = '^##\s*\[' + [regex]::Escape($version) + '\]'
        if (-not ($changelogLines | Where-Object { $_ -match $sectionPattern })) {
            $problems.Add("installer/version.txt says $version, but CHANGELOG.md has no '## [$version]' section.")
        }
    }
}

# --- 9. The tool catalogue in the skills must cover the registry, argument by argument -------
# Check 5 only asks for a mention somewhere under skills/. An agent, though, needs the signature:
# which arguments a call must carry. That is skills/.../references/tool-catalog.md, generated from
# docs/tools-list.json (a snapshot of tools/list, taken by docs/dump-tools.ps1 because the schemas
# are built in C# at registration time and can only be read from the running server).
#
# Three ways this drifts, all checked here: a tool registered but missing from the snapshot, a
# snapshot entry for a tool that no longer exists, and a catalogue that was not regenerated after
# the snapshot changed. The catalogue text is rebuilt in memory and compared byte for byte.
$toolsListPath = Join-Path $repoRoot 'docs\tools-list.json'
$catalogPath = Join-Path $repoRoot 'skills\coreldraw-mcp-drawing\references\tool-catalog.md'

if (-not (Test-Path $toolsListPath)) {
    $problems.Add("Missing docs\tools-list.json: the tool catalogue cannot be checked (run docs\dump-tools.ps1).")
}
else {
    $snapshot = [System.IO.File]::ReadAllText($toolsListPath, $utf8) | ConvertFrom-Json
    $snapshotNames = @($snapshot.tools | ForEach-Object { $_.name })

    foreach ($name in $registered) {
        if ($snapshotNames -notcontains $name) {
            $problems.Add("Tool '$name' is registered but absent from docs\tools-list.json - run docs\dump-tools.ps1 and docs\generate-tool-catalog.ps1.")
        }
    }
    foreach ($name in $snapshotNames) {
        if ($registered -notcontains $name) {
            $problems.Add("docs\tools-list.json describes '$name', which the registry does not define - rerun docs\dump-tools.ps1.")
        }
    }

    . (Join-Path $repoRoot 'docs\generate-tool-catalog.ps1')
    $expectedCatalog = Get-ToolCatalogText $snapshot

    if ($expectedCatalog -match '(?m)^## Uncategorised') {
        # $groups comes from the generator that was just dot-sourced.
        $placed = @($groups | ForEach-Object { $_.Tools })
        $loose = @($snapshot.tools | ForEach-Object { $_.name } | Where-Object { $placed -notcontains $_ })
        $problems.Add("docs\generate-tool-catalog.ps1 has no group for: $($loose -join ', '). The catalogue ends in an Uncategorised section until they are placed.")
    }

    if (-not (Test-Path $catalogPath)) {
        $problems.Add("Missing skills\coreldraw-mcp-drawing\references\tool-catalog.md - run docs\generate-tool-catalog.ps1.")
    }
    else {
        $actualCatalog = ([System.IO.File]::ReadAllText($catalogPath, $utf8)) -replace "`r`n", "`n"
        if ($actualCatalog -ne $expectedCatalog) {
            $problems.Add("skills\coreldraw-mcp-drawing\references\tool-catalog.md is out of date - run docs\generate-tool-catalog.ps1.")
        }
    }
}

# --- 10. The skills must not grow a second copy of the tool signatures -----------------------
# tool-catalog.md owns the argument tables because it is generated from tools/list; a hand-written
# copy goes stale the moment a schema changes. That is exactly what happened to tool-reference.md:
# ten signature tables, 63 % of the file, restating the catalogue - so the rules and traps it is the
# only owner of were drowning in duplicates. This check keeps the ownership split (the other half,
# rules and traps, has no owner but tool-reference.md). The word ceilings are a soft backstop, set
# well above the current values (1442 words for a SKILL.md, 3379 for the largest reference), so they
# only fire on real sprawl rather than on every wording change.
$skillNoCatalog = @($skillFiles | Where-Object { $_.Name -ne 'tool-catalog.md' })
foreach ($file in $skillNoCatalog) {
    $relative = $file.FullName.Substring($repoRoot.Length).Replace('\', '/').TrimStart('/')
    $lines = Read-Lines $file.FullName
    for ($i = 0; $i -lt $lines.Count; $i++) {
        # Only a "Tool | <arguments>" table is a signature table. formats.md legitimately carries
        # "Tool | Equivalent", and the selector table in SKILL.md is "Argument | Meaning"; neither
        # duplicates the catalogue.
        if ($lines[$i] -match '^\|\s*Tool\s*\|\s*(Key arguments|Arguments|Parameters|Must pass|Required|Optional)\s*\|') {
            $problems.Add("$relative`:$($i + 1) repeats a tool signature table; tool-catalog.md owns those.")
        }
    }
}

foreach ($file in $skillFiles) {
    $relative = $file.FullName.Substring($repoRoot.Length).Replace('\', '/').TrimStart('/')
    $words = [regex]::Matches([System.IO.File]::ReadAllText($file.FullName, $utf8), '\S+').Count
    $ceiling = if ($file.Name -eq 'SKILL.md') { 2000 } else { 4000 }
    if ($words -gt $ceiling) {
        $problems.Add("$relative has $words words; the ceiling for its kind of file is $ceiling.")
    }
}

# --- Report --------------------------------------------------------------------------------
if ($problems.Count -eq 0) {
    Write-Host "docs check: OK ($($markdownFiles.Count) files, $($enHeadings.Count) headings paired)" -ForegroundColor Green
    exit 0
}

Write-Host "docs check: $($problems.Count) problem(s)" -ForegroundColor Red
foreach ($problem in $problems) { Write-Host "  - $problem" -ForegroundColor Yellow }
exit 1
