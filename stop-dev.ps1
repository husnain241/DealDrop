#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$manifest = Join-Path $PSScriptRoot '.tmp/dealdrop-dev/processes.jsonl'
if (!(Test-Path $manifest)) {
    Write-Host 'No hybrid session is recorded.'
    return
}

foreach ($record in (Get-Content $manifest | ForEach-Object { ConvertFrom-Json $_ })) {
    $process = Get-Process -Id $record.Id -ErrorAction SilentlyContinue
    if ($process -and $process.StartTime.ToFileTimeUtc().ToString() -eq $record.Started) {
        # dotnet run and Angular can both start child processes.
        & taskkill.exe /PID $record.Id /T /F | Out-Null
        if ($LASTEXITCODE -ne 0 -and !$process.HasExited) {
            throw "Unable to stop $($record.Name) (PID $($record.Id))."
        }
    }
}

Push-Location $PSScriptRoot
try {
    & docker compose -f docker-compose.yml -f docker-compose.hybrid.yml stop postgres redis
    if ($LASTEXITCODE -ne 0) { throw 'Unable to stop PostgreSQL and Redis.' }
    Remove-Item -LiteralPath $manifest
    Write-Host 'Hybrid services stopped. Database and Redis volumes were preserved.'
} finally {
    Pop-Location
}
