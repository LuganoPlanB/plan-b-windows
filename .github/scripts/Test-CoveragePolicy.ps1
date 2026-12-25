#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

[CmdletBinding()]
param(
    [Parameter(Mandatory)][object[]]$Reports,
    [Parameter(Mandatory)][string]$RepositoryRoot,
    [string]$PolicyPath = (Join-Path $RepositoryRoot 'coverage-policy.json'),
    [Parameter(Mandatory)][string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
$policy = Get-Content -LiteralPath $PolicyPath -Raw | ConvertFrom-Json
if ($policy.version -ne 1 -or $policy.minimumLinePercent -ne 80 -or
    @($policy.targets).Count -eq 0 -or @($policy.targets | Sort-Object -Unique).Count -ne @($policy.targets).Count -or
    $null -eq $policy.newLogic -or !$policy.scopeReason) { throw 'Invalid coverage policy.' }
$scope = @($policy.newLogic)
if (@($scope | Sort-Object -Unique).Count -ne $scope.Count) { throw 'Duplicate scoped source.' }
foreach ($path in $scope) {
    $absolute = [IO.Path]::GetFullPath($path, $root)
    if (!$absolute.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
        !(Test-Path -LiteralPath $absolute -PathType Leaf) -or [IO.Path]::GetExtension($path) -ne '.cs') { throw "Invalid scoped source: $path" }
}
$result = [ordered]@{ succeeded = $false; observedAt = [DateTime]::UtcNow.ToString('o'); threshold = 80
    scopeStatus = $(if ($scope.Count) { 'scoped' } else { 'no-new-deterministic-logic' }); targets = @() }
try {
    if (@($Reports | Where-Object { $_.framework -notin $policy.targets }).Count) { throw 'Unexpected coverage target.' }
    foreach ($target in $policy.targets) {
        $inputs = @($Reports | Where-Object framework -eq $target)
        if (!$inputs.Count) { throw "Missing coverage target: $target" }
        $identities = @{}
        $sources = @{}
        foreach ($inputReport in $inputs) {
            if (!$inputReport.project -or !(Test-Path -LiteralPath $inputReport.report -PathType Leaf)) { throw "Missing coverage report: $target" }
            $hash = (Get-FileHash -LiteralPath $inputReport.report -Algorithm SHA256).Hash
            if ($identities.ContainsKey($inputReport.project)) {
                if ($identities[$inputReport.project] -ne $hash) { throw "Conflicting duplicate report: $target/$($inputReport.project)" }
                continue
            }
            $identities[$inputReport.project] = $hash
            [xml]$xml = Get-Content -LiteralPath $inputReport.report -Raw
            $classes = @($xml.SelectNodes('/coverage/packages/package/classes/class'))
            if (!$classes.Count) { throw "Empty coverage report: $target/$($inputReport.project)" }
            $reportSources = @{}
            foreach ($class in $classes) {
                $filename = [string]$class.filename
                if (!$filename) { throw 'Coverage class lacks source filename.' }
                $candidates = @([IO.Path]::GetFullPath($filename, $root)) + @($xml.SelectNodes('/coverage/sources/source') | ForEach-Object {
                    [IO.Path]::GetFullPath((Join-Path $_.InnerText $filename), $root)
                })
                $absolute = @($candidates | Where-Object { $_.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -Unique)
                if ($absolute.Count -ne 1) { throw "Unmapped coverage source: $filename" }
                $relative = [IO.Path]::GetRelativePath($root, $absolute[0]).Replace('\', '/')
                if (!$reportSources.ContainsKey($relative)) { $reportSources[$relative] = @{} }
                foreach ($line in $class.SelectNodes('lines/line')) {
                    $number = 0; $hits = 0
                    if (![int]::TryParse([string]$line.number, [ref]$number) -or $number -lt 1 -or
                        ![int]::TryParse([string]$line.hits, [ref]$hits) -or $hits -lt 0) { throw "Malformed coverage line: $relative" }
                    # Nested classes may share source lines. A source line earns credit once.
                    $reportSources[$relative][$number] = ($reportSources[$relative][$number] -eq $true -or $hits -gt 0)
                }
            }
            if (!@($reportSources.Values | Where-Object Count -gt 0).Count) { throw "Empty coverage lines: $target" }
            foreach ($path in $reportSources.Keys) {
                $lines = $reportSources[$path]
                if ($sources.ContainsKey($path)) {
                    if (Compare-Object @($sources[$path].Keys | Sort-Object) @($lines.Keys | Sort-Object)) { throw "Conflicting source line inventory: $target/$path" }
                    foreach ($number in $lines.Keys) { $sources[$path][$number] = ($sources[$path][$number] -or $lines[$number]) }
                } else { $sources[$path] = $lines }
            }
        }
        $files = @(foreach ($path in $scope) {
            if (!$sources.ContainsKey($path) -or !$sources[$path].Count) { throw "Missing scoped coverage: $target/$path" }
            $lines = $sources[$path]
            $covered = @($lines.Values | Where-Object { $_ }).Count
            @{ path = $path; covered = $covered; total = $lines.Count; percent = 100.0 * $covered / $lines.Count; passed = ($covered * 100 -ge 80 * $lines.Count) }
        })
        $result.targets += @{ framework = $target; reportCount = $identities.Count; sourceCount = $sources.Count; files = $files }
        if (@($files | Where-Object { !$_.passed }).Count) { throw "Coverage below 80%: $target" }
    }
    $result.succeeded = $true
} catch { $result.error = $_.Exception.Message; throw } finally {
    $result | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $OutputPath -Encoding utf8
}
