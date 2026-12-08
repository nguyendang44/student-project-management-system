# Configure development secrets only. Database installation: database/StudentProjectsFull.sql once.
# Run from the project root: powershell -ExecutionPolicy Bypass -File .\scripts\setup-auth.ps1
$ErrorActionPreference = 'Stop'
$backend = Join-Path $PSScriptRoot '..\backend'
$api = Join-Path $backend 'StudentProjects.Api'
$infra = Join-Path $backend 'StudentProjects.Infrastructure'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 10 SDK required.' }

Push-Location $backend
try {
    dotnet restore 'StudentProjects.sln'
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
    dotnet build 'StudentProjects.sln' --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

    $bytes = New-Object byte[] 48
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $jwtKey = [Convert]::ToBase64String($bytes)
    dotnet user-secrets set 'Jwt:Key' $jwtKey --project $api | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'JWT secret setup failed' }

    $email = Read-Host 'Enter development Admin email'
    if (-not $email -or -not $email.Contains('@')) { throw 'Valid admin email required' }
    $password = Read-Host 'Enter development Admin password (12+ characters)' -AsSecureString
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
    try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
    if ($plain.Length -lt 12) { throw 'Password must have at least 12 characters' }
    dotnet user-secrets set 'AuthBootstrap:Email' $email --project $api | Out-Null
    dotnet user-secrets set 'AuthBootstrap:Password' $plain --project $api | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Admin bootstrap secret setup failed' }
    Remove-Variable plain -ErrorAction SilentlyContinue
    Write-Host 'Secrets configured. This helper does not create or update the database.'
    Write-Host 'Fresh database: run database/StudentProjectsFull.sql once in SSMS. See database/README.md.'
    Write-Host 'Start API with: dotnet run --project backend\StudentProjects.Api'
    Write-Host 'The Admin account will be created on first development API startup.'
}
finally { Pop-Location }
