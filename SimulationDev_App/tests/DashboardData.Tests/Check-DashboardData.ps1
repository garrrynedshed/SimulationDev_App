param([string]$Hub = 'F:\AgentHub_ViewPlatform')
$ErrorActionPreference='Stop'
. (Join-Path $Hub 'read-management-dashboard.ps1')
$root=(Resolve-Path "$PSScriptRoot/../..").Path
function Assert($ok,$message) { if (!$ok) {throw $message} }
$m=Read-ManagementDashboard $root
$d=$m.dashboard
Assert (!$d.issues.Count) ($d.issues -join ', ')
$must=@($m.requirements | Where-Object priority -eq Must)
$passed=@($must | Where-Object {$_.score -ge $d.gate -and $_.blocker -eq 'none'})
Assert ($d.gate -eq 70 -and $m.confidence -eq 45 -and $passed.Count -eq 4 -and $must.Count -eq 6) 'Gate tally'
Assert (@($must | Where-Object proven).Count -eq 1) 'Proof tally'
Assert (@($d.tasks | Where-Object role -match 'student').Count -gt 0) 'Student assignments'
Assert (@($d.tokens | Where-Object {$null -eq $_.owner}).Count -eq 1) 'Unattributed bucket'
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('hub-metrics-'+[guid]::NewGuid())
try {
    $dir=New-Item -ItemType Directory -Path "$fixture/dashboard" -Force
    $path=Join-Path $dir.FullName 'tokens.json'
    $record=@{schemaVersion=1;coverage='fixture';asOfUtc='2026-12-06T00:00:00Z';tokens=@(@{owner='A';total=0},@{owner='B';total=$null})}
    $record | ConvertTo-Json -Depth 4 | Set-Content $path
    $one=(Read-ManagementDashboard $fixture).dashboard
    Assert ($one.issues.Count -eq 2 -and $one.tokens.Count -eq 3 -and $null -ne $one.tokens[0].total -and $null -eq $one.tokens[1].total) 'Missing inputs or null vs zero'
    $record.tokens[0].total=12
    $record | ConvertTo-Json -Depth 4 | Set-Content $path
    Assert ((Read-ManagementDashboard $fixture).dashboard.tokens[0].total -eq 12) 'Refresh'
    $record.tokens[1].owner='A'
    $record | ConvertTo-Json -Depth 4 | Set-Content $path
    $bad=(Read-ManagementDashboard $fixture).dashboard
    Assert ($bad.issues.Count -eq 3 -and $null -eq $bad.tokens[0].total) 'Duplicate bucket'
} finally {
    if ([IO.Path]::GetDirectoryName($fixture) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and (Test-Path $fixture)) {Remove-Item -LiteralPath $fixture -Recurse -Force}
}
"PASS gate 70, confidence 45, 4/6 at gate, 1/6 proven, student ledger, token attribution, refresh and malformed input"
