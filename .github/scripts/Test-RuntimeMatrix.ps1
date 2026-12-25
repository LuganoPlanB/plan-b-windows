#requires -Version 7.0
param([string]$ArtifactsDirectory = 'artifacts')
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$run = Join-Path ([IO.Path]::GetFullPath($ArtifactsDirectory, $root)) "matrix-fixtures/$([Guid]::NewGuid().ToString('N'))"
$profiles = @('x64')
$projects = @(git -C $root ls-files --cached --others --exclude-standard '*.csproj')
if ($LASTEXITCODE -ne 0) { throw 'Project discovery failed.' }
$sdkProjects = @($projects | Where-Object { $_ -like 'PlanB Desktop/*' -and ([xml](Get-Content (Join-Path $root $_) -Raw)).Project.Sdk })
$solution = Get-Content (Join-Path $root 'PlanB Desktop/PlanB Desktop.sln') -Raw
$solutionProjects = @([regex]::Matches($solution, '= "[^"]+", "([^"]+\.csproj)"') | ForEach-Object { 'PlanB Desktop/' + $_.Groups[1].Value.Replace('\', '/') })
if (!$solutionProjects.Count -or @($solutionProjects | Where-Object { $_ -notin $sdkProjects }).Count) { throw 'Supported solution contains an unsupported project.' }
# Include maintained SDK projects outside the solution, including new benchmarks.
$locks = @($sdkProjects | ForEach-Object { ([IO.Path]::GetDirectoryName($_).Replace('\', '/')) + '/packages.lock.json' } | Sort-Object -Unique)
function Assert-Matrix([string]$Directory) {
    $publish = Join-Path $Directory 'PlanB Desktop/PlanB Desktop/Properties/PublishProfiles'
    $actual = @(Get-ChildItem $publish -Filter '*.pubxml' | ForEach-Object BaseName | Sort-Object)
    if ($actual.Count -ne $profiles.Count -or (Compare-Object $profiles $actual)) { throw 'Invalid publish profile inventory.' }
    $wrappers = @(Get-ChildItem (Join-Path $Directory 'Installer') -Filter 'PlanBWindows_*.nsi' | ForEach-Object { $_.BaseName -replace '^PlanBWindows_', '' } | Sort-Object)
    if ($wrappers.Count -ne $profiles.Count -or (Compare-Object $profiles $wrappers)) { throw 'Invalid installer profile inventory.' }
    $build = Get-Content (Join-Path $Directory 'build.ps1') -Raw
    $rows = @([regex]::Matches($build, "profile = '([^']+)'; platform = '([^']+)'; framework = '([^']+)'") | ForEach-Object { @{profile=$_.Groups[1].Value;platform=$_.Groups[2].Value;framework=$_.Groups[3].Value} })
    if ($rows.Count -ne $profiles.Count -or (Compare-Object $profiles @($rows.profile | Sort-Object))) { throw 'Invalid build profile inventory.' }
    foreach ($name in $profiles) {
        [xml]$xml = Get-Content (Join-Path $publish "$name.pubxml") -Raw
        $p = $xml.Project.PropertyGroup
        $arc = 'x64'
        $platform = 'x64'
        $row = @($rows | Where-Object profile -eq $name)[0]
        if ($row.platform -cne $platform -or $row.framework -cne 'net10.0-windows') { throw "Invalid build runtime: $name" }
        if ($p.TargetFramework -ne 'net10.0-windows' -or $p.RuntimeIdentifier -ne "win-$name" -or
            $p.SelfContained -ne 'True' -or $p.Platform -ne $platform -or
            $p.PublishDir -ne "bin\Release\net10.0-windows\publish-$arc\" -or $p.DefineConstants -notmatch 'ENABLEFIRSTRUN') { throw "Invalid publish runtime: $name" }
        $nsi = Get-Content (Join-Path $Directory "Installer/PlanBWindows_$name.nsi") -Raw
        $declarations = @($nsi -split '\r?\n')
        if ($declarations -cnotcontains '!define NETTARGET "net10.0-windows"' -or $declarations -cnotcontains "!define ARCNAME `"$arc`"") { throw "Invalid installer runtime: $name" }
    }
    foreach ($path in $locks) {
        if (!(Test-Path -LiteralPath (Join-Path $Directory $path) -PathType Leaf)) { throw "Missing shipping lock: $path" }
        $lock = Get-Content (Join-Path $Directory $path) -Raw | ConvertFrom-Json -AsHashtable
        if ($lock.dependencies.Count -ne 2 -or @($lock.dependencies.Keys | Where-Object { $_ -notmatch '^net10\.0-windows7\.0(/win-x64)?$' }).Count) { throw "Invalid lock targets: $path" }
        foreach ($group in $lock.dependencies.Values) {
            if (@($group.Keys | Where-Object { $_ -like 'Microsoft.NETFramework.ReferenceAssemblies*' }).Count) { throw "Retired reference package: $path" }
        }
    }
    $policy = Get-Content (Join-Path $Directory 'coverage-policy.json') -Raw | ConvertFrom-Json
    if (@($policy.targets).Count -ne 1 -or $policy.targets[0] -ne 'net10.0-windows' -or $policy.minimumLinePercent -ne 80) { throw 'Invalid shipping coverage targets.' }
}
Assert-Matrix $root
New-Item -ItemType Directory -Path $run -Force | Out-Null
$files = @('build.ps1', 'coverage-policy.json') + $locks + @(Get-ChildItem "$root/PlanB Desktop/PlanB Desktop/Properties/PublishProfiles" -Filter '*.pubxml' | ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName) }) + @(Get-ChildItem "$root/Installer" -Filter 'PlanBWindows_*.nsi' | ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName) })
$checks = @(@{scenario='shipping-matrix';passed=$true})
$expectedFailures = @{
    'missing-profile'='Invalid publish profile inventory.'; 'extra-profile'='Invalid publish profile inventory.'
    'retired-lock-target'="Invalid lock targets: $($locks[0])"; 'changed-coverage-target'='Invalid shipping coverage targets.'
    'wrong-rid'='Invalid publish runtime: x64'; 'wrong-platform'='Invalid build runtime: x64'
    'missing-lock'="Missing shipping lock: $($locks[0])"
}
foreach ($case in $expectedFailures.Keys | Sort-Object) {
    $fixture = Join-Path $run $case
    foreach ($path in $files) { $destination = Join-Path $fixture $path; New-Item -ItemType Directory -Path (Split-Path $destination) -Force | Out-Null; Copy-Item -LiteralPath (Join-Path $root $path) -Destination $destination }
    $publish = Join-Path $fixture 'PlanB Desktop/PlanB Desktop/Properties/PublishProfiles'
    switch ($case) {
        missing-profile { Remove-Item -LiteralPath (Join-Path $publish 'x64.pubxml') }
        extra-profile { Copy-Item -LiteralPath (Join-Path $publish 'x64.pubxml') -Destination (Join-Path $publish 'retired.pubxml') }
        retired-lock-target { $path=Join-Path $fixture $locks[0]; $data=Get-Content $path -Raw | ConvertFrom-Json -AsHashtable; $data.dependencies['retired-target']=@{}; $data | ConvertTo-Json -Depth 100 | Set-Content $path }
        changed-coverage-target { $path=Join-Path $fixture 'coverage-policy.json'; (Get-Content $path -Raw).Replace('net10.0-windows','retired-target') | Set-Content $path }
        wrong-rid { $path=Join-Path $publish 'x64.pubxml'; (Get-Content $path -Raw).Replace('win-x64','retired-rid') | Set-Content $path }
        wrong-platform { $path=Join-Path $fixture 'build.ps1'; (Get-Content $path -Raw).Replace("profile = 'x64'; platform = 'x64'", "profile = 'x64'; platform = 'retired-platform'") | Set-Content $path }
        missing-lock { Remove-Item -LiteralPath (Join-Path $fixture $locks[0]) }
    }
    $failure=$null
    try { Assert-Matrix $fixture } catch { $failure=$_.Exception.Message }
    if ($failure -cne $expectedFailures[$case]) { throw "Matrix fixture $case failed incorrectly: $failure" }
    $checks += @{scenario=$case;passed=$true;expectedFailure=$failure}
}
$checks | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $run 'summary.json')
Write-Host "Runtime matrix contracts: $($checks.Count) passed. Evidence: $run/summary.json"
