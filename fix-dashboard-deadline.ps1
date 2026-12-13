param([string]$ProjectRoot = (Get-Location).Path)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = [System.IO.Path]::GetFullPath($ProjectRoot)
if (-not (Test-Path -LiteralPath (Join-Path $root 'backend/StudentProjects.Api/StudentProjects.Api.csproj') -PathType Leaf)) {
    throw 'Run this script from the project root, or pass -ProjectRoot with that folder.'
}
$changes = @(
    [pscustomobject]@{
        RelativePath = 'backend/StudentProjects.Api/Endpoints/V08Endpoints.cs'
        Old = @'
m.DeadlineAt.ToOffset(TimeSpan.FromHours(7)).Date >= today && m.DeadlineAt.ToOffset(TimeSpan.FromHours(7)).Date <= today.AddDays(7))
'@
        New = @'
// Compare instants within Vietnam calendar boundaries; an unset MaxValue deadline must not be converted to UTC+7.
                    m.DeadlineAt >= new DateTimeOffset(today, TimeSpan.FromHours(7)) &&
                    m.DeadlineAt < new DateTimeOffset(today.AddDays(8), TimeSpan.FromHours(7)))
'@
    },
    [pscustomobject]@{
        RelativePath = 'backend/StudentProjects.Api/Services/StudentDashboardData.cs'
        Old = @'
        bool DueSoon(DateTimeOffset at)
        {
            var date = DateOnly.FromDateTime(at.ToOffset(TimeSpan.FromHours(7)).Date);
            return date >= today && date <= today.AddDays(7);
        }
'@
        New = @'
        // Compare instants instead of converting a possibly unset MaxValue deadline.
        var upcomingStart = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7));
        var upcomingEnd = upcomingStart.AddDays(8);
        bool DueSoon(DateTimeOffset at) => at >= upcomingStart && at < upcomingEnd;
'@
    }
)
$plan = @()
foreach ($change in $changes) {
    $path = Join-Path $root $change.RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing source file: $($change.RelativePath). No files changed." }
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $text = [System.IO.File]::ReadAllText($path)
    $normalized = $text.Replace("`r`n", "`n")
    $old = $change.Old.Replace("`r`n", "`n")
    $new = $change.New.Replace("`r`n", "`n")
    $oldCount = [regex]::Matches($normalized, [regex]::Escape($old)).Count
    $newCount = [regex]::Matches($normalized, [regex]::Escape($new)).Count
    if ($oldCount -eq 0 -and $newCount -eq 1) { Write-Host "Already fixed: $($change.RelativePath)"; continue }
    if ($oldCount -ne 1 -or $newCount -ne 0) {
        throw "Source differs from the supported version: $($change.RelativePath). No files changed. Send this file for a matching fix."
    }
    $updated = $normalized.Replace($old, $new)
    if ($text.Contains("`r`n")) { $updated = $updated.Replace("`n", "`r`n") }
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191
    $plan += [pscustomobject]@{ Path = $path; RelativePath = $change.RelativePath; Updated = $updated; HasBom = $hasBom }
}
if ($plan.Count -eq 0) { Write-Host 'Dashboard date fix is already applied.'; return }
$backupRoot = Join-Path $root ('backup-dashboard-date-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
# Validate every source first and back up every target before any source write.
foreach ($item in $plan) {
    $backup = Join-Path $backupRoot $item.RelativePath
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($backup)) | Out-Null
    [System.IO.File]::Copy($item.Path, $backup, $false)
}
$written = @()
try {
    foreach ($item in $plan) {
        $encoding = New-Object System.Text.UTF8Encoding -ArgumentList ([bool]$item.HasBom)
        $written += $item
        [System.IO.File]::WriteAllText($item.Path, $item.Updated, $encoding)
    }
} catch {
    foreach ($item in $written) {
        [System.IO.File]::Copy((Join-Path $backupRoot $item.RelativePath), $item.Path, $true)
    }
    throw
}
Write-Host "Fixed $($plan.Count) source file(s). Backup: $backupRoot"
Write-Host 'No SQL or database data changes. Restart the backend and refresh the Dashboard.'
