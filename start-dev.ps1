#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$state = Join-Path $root '.tmp/dealdrop-dev'
$manifest = Join-Path $state 'processes.jsonl'
$tls = Join-Path $root '.tmp/dealdrop-https'
$cert = Join-Path $tls 'localhost.pem'
$key = Join-Path $tls 'localhost.key'
$web = Join-Path $root 'frontend/dealdrop-web'
$redisSecret = Join-Path $root '.env.redis'
$compose = @('compose', '-f', 'docker-compose.yml', '-f', 'docker-compose.hybrid.yml')
$projects = [ordered]@{
    'payment-mock' = 'src/DealDrop.PaymentMock'
    api = 'src/DealDrop.Api'
    worker = 'src/DealDrop.Worker'
}

function Start-DevProcess($name, $file, $arguments, $directory, $settings) {
    $previous = @{}
    try {
        foreach ($variable in $settings.Keys) {
            $previous[$variable] = [Environment]::GetEnvironmentVariable($variable)
            [Environment]::SetEnvironmentVariable($variable, $settings[$variable])
        }
        $process = Start-Process -FilePath $file -ArgumentList $arguments -WorkingDirectory $directory `
            -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $state "$name.log") `
            -RedirectStandardError (Join-Path $state "$name.error.log")
        $record = @{ Name = $name; Id = $process.Id; Started = $process.StartTime.ToFileTimeUtc().ToString() }
        Add-Content -LiteralPath $manifest -Value (ConvertTo-Json -InputObject $record -Compress)
        $process
    } finally {
        foreach ($variable in $previous.Keys) {
            [Environment]::SetEnvironmentVariable($variable, $previous[$variable])
        }
    }
}

function Wait-DevHttp($url, $expectedStatus, $timeoutSeconds) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSeconds)
    do {
        if ($processes | Where-Object HasExited) { throw "A local service exited. Check the logs in $state." }
        $status = & curl.exe --noproxy '*' --silent --max-time 2 --cacert $cert --output NUL --write-out '%{http_code}' $url
        if ($LASTEXITCODE -eq 0 -and $status -eq $expectedStatus) { return }
        Start-Sleep -Milliseconds 750
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Startup probe failed for $url (last HTTP status $status). Check the logs in $state."
}

Push-Location $root
try {
    if (Test-Path $manifest) { throw 'A hybrid session is recorded. Run .\stop-dev.ps1 before starting again.' }
    foreach ($path in @('.env', $redisSecret, $cert, $key, "$web/node_modules/@angular/cli/bin/ng.js")) {
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Missing $path. Follow the hybrid prerequisites in README.md."
        }
    }
    $listeners = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    $busyPorts = @($listeners.Port | Where-Object { $_ -in 4200, 5081, 7080 } | Sort-Object -Unique)
    if ($busyPorts.Count) { throw "Free the local development ports first ($($busyPorts -join ', '))." }

    # Read Compose's effective settings without printing credentials or parsing dotenv ourselves.
    $resolved = & docker @compose config --format json
    if ($LASTEXITCODE -ne 0) { throw 'Unable to resolve the hybrid Compose configuration.' }
    $services = ($resolved -join "`n" | ConvertFrom-Json).services
    $postgresPort = ($services.postgres.ports | Where-Object target -eq 5432).published
    $redisPort = ($services.redis.ports | Where-Object target -eq 6379).published
    foreach ($project in $projects.Values) {
        & dotnet build $project --nologo --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $project." }
    }

    New-Item -ItemType Directory -Path $state -Force | Out-Null
    New-Item -ItemType File -Path $manifest | Out-Null
    try {
        & docker @compose stop frontend api worker payment-mock
        if ($LASTEXITCODE -ne 0) { throw 'Unable to stop the containerized application services.' }
        & docker @compose up -d --no-build --wait postgres redis
        if ($LASTEXITCODE -ne 0) { throw 'Unable to start PostgreSQL and Redis.' }

        $processes = foreach ($name in $projects.Keys) {
            $settings = @{
                DOTNET_ENVIRONMENT = 'Development'
                ASPNETCORE_ENVIRONMENT = 'Development'
                Postgres__Host = '127.0.0.1'
                Postgres__Port = [string]$postgresPort
            }
            $services.$name.environment.PSObject.Properties | Where-Object {
                $_.Name -in 'Postgres__Database', 'Postgres__Username', 'Postgres__Password' -or
                $_.Name -like 'DealLifecycle__*' -or $_.Name -like 'ReservationExpiration__*' -or
                $_.Name -like 'PaymentMock__*' -or $_.Name -like 'Waitlist__*'
            } | ForEach-Object { $settings[$_.Name] = [string]$_.Value }
            if ($name -ne 'payment-mock') {
                $settings.Redis__Endpoint = "127.0.0.1:$redisPort"
                $settings.Redis__PasswordFile = $redisSecret
                $settings.PaymentMock__BaseUrl = 'http://127.0.0.1:5081'
            }
            if ($name -eq 'api') {
                $settings.ASPNETCORE_URLS = 'https://localhost:7080'
                $settings.Kestrel__Certificates__Default__Path = $cert
                $settings.Kestrel__Certificates__Default__KeyPath = $key
                $settings.ReverseProxy__KnownProxy = $null
                $settings.ASPNETCORE_FORWARDEDHEADERS_ENABLED = $null
            }
            if ($name -eq 'payment-mock') { $settings.ASPNETCORE_URLS = 'http://127.0.0.1:5081' }
            Start-DevProcess $name 'dotnet' "run --project $($projects[$name]) --no-build --no-launch-profile" $root $settings
        }
        $processes += Start-DevProcess 'frontend' 'node' `
            "./node_modules/@angular/cli/bin/ng.js serve --host localhost --ssl --ssl-cert `"$cert`" --ssl-key `"$key`"" `
            $web @{ NODE_EXTRA_CA_CERTS = $cert; NODE_TLS_REJECT_UNAUTHORIZED = '1' }

        Wait-DevHttp 'http://127.0.0.1:5081/health' '200' 30
        Wait-DevHttp 'https://localhost:4200/api/v1/auth/csrf' '204' 180
        Write-Host "DealDrop is ready at https://localhost:4200. Logs are in $state."
    } catch {
        try { & (Join-Path $root 'stop-dev.ps1') } catch { Write-Warning $_.Exception.Message }
        throw
    }
} finally {
    Pop-Location
}
