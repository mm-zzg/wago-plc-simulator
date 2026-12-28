[CmdletBinding()]
param(
    [string]$ServiceName = 'WagoCloudDeviceSimulator',
    [string]$DisplayName = 'WAGO Cloud Device Simulator',
    [string]$Description = 'Simulates WAGO devices and publishes WAGO Protocol telemetry to WAGO Cloud or an on-premise MQTT broker.',
    [string]$InstallDir = 'C:\Program Files\WagoCloudDeviceSimulator',
    [int]$Port = 5883,
    [string]$ListenAddress = 'localhost',
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if ($env:OS -ne 'Windows_NT') {
    throw 'This script can only be run on Windows.'
}

if (-not (Test-IsAdministrator)) {
    throw 'Administrator privileges are required. Open PowerShell as Administrator and run this script again.'
}

if ($Port -lt 1 -or $Port -gt 65535) {
    throw "Port must be between 1 and 65535."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectPath = Join-Path $repoRoot 'WagoCloudDeviceSimulator.csproj'
if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "Project file not found at '$projectPath'."
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK was not found on PATH. Install the .NET 10 SDK and run the script again.'
}

if (-not (Get-Command npm -ErrorAction SilentlyContinue)) {
    throw 'Node.js/npm was not found on PATH. Install Node.js 22 LTS and run the script again.'
}

$publishDir = Join-Path ([System.IO.Path]::GetTempPath()) ("wago-simulator-publish-" + [Guid]::NewGuid().ToString('N'))
$serviceDeleted = $false
$serviceCreated = $false

try {
    $clientAppDir = Join-Path $repoRoot 'ClientApp'
    Write-Host "Building SPA static files..." -ForegroundColor Cyan
    Push-Location $clientAppDir
    try {
        & npm install
        if ($LASTEXITCODE -ne 0) {
            throw "npm install failed with exit code $LASTEXITCODE."
        }

        & npm run build -- --configuration production
        if ($LASTEXITCODE -ne 0) {
            throw "Angular production build failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    $spaDistDir = Join-Path $clientAppDir 'dist\browser'
    if (-not (Test-Path -LiteralPath (Join-Path $spaDistDir 'index.html'))) {
        throw "Compiled SPA static files were not found at '$spaDistDir'."
    }

    Write-Host "Publishing application to a temporary directory..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

    & dotnet publish $projectPath --configuration Release --output $publishDir --property:SkipSpaBuild=true
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $publishedWwwroot = Join-Path $publishDir 'wwwroot'
    New-Item -ItemType Directory -Path $publishedWwwroot -Force | Out-Null
    Copy-Item -Path (Join-Path $spaDistDir '*') -Destination $publishedWwwroot -Recurse -Force

    $publishedDll = Join-Path $publishDir 'WagoCloudDeviceSimulator.dll'
    $publishedIndex = Join-Path $publishedWwwroot 'index.html'
    if (-not (Test-Path -LiteralPath $publishedDll)) {
        throw "Published output is missing '$publishedDll'."
    }
    if (-not (Test-Path -LiteralPath $publishedIndex)) {
        throw "Published output is missing the compiled SPA static files at '$publishedIndex'."
    }

    $existingService = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($existingService) {
        Write-Host "Stopping existing service '$ServiceName'..." -ForegroundColor Cyan
        if ($existingService.Status -ne 'Stopped') {
            Stop-Service -Name $ServiceName -Force
            $existingService.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
        }

        Write-Host "Removing existing service registration '$ServiceName'..." -ForegroundColor Cyan
        & sc.exe delete $ServiceName | Out-Null
        $serviceDeleted = $true

        $deadline = (Get-Date).AddSeconds(30)
        do {
            Start-Sleep -Milliseconds 500
            $remaining = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        } while ($remaining -and (Get-Date) -lt $deadline)

        if ($remaining) {
            throw "Service '$ServiceName' is still marked for deletion. Close Services Manager (services.msc) if it is open, then run the script again."
        }
    }

    Write-Host "Copying application files to '$InstallDir'..." -ForegroundColor Cyan
    if (-not (Test-Path -LiteralPath $InstallDir)) {
        New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    }

    $robocopy = @(
        $publishDir, $InstallDir,
        '/MIR', '/XD', 'App_Data',
        '/NFL', '/NDL', '/NJH', '/NJS', '/NP'
    )
    & robocopy.exe @robocopy | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "Failed to copy application files (robocopy exit code $LASTEXITCODE)."
    }

    $installedIndex = Join-Path $InstallDir 'wwwroot\index.html'
    if (-not (Test-Path -LiteralPath $installedIndex)) {
        throw "Installed folder is missing the compiled SPA static files at '$installedIndex'."
    }

    $appDataDir = Join-Path $InstallDir 'App_Data'
    New-Item -ItemType Directory -Path $appDataDir -Force | Out-Null

    $urls = "http://${ListenAddress}:${Port}"
    $exePath = Join-Path $InstallDir 'WagoCloudDeviceSimulator.exe'
    $dllPath = Join-Path $InstallDir 'WagoCloudDeviceSimulator.dll'
    if (Test-Path -LiteralPath $exePath) {
        $binaryPath = "`"$exePath`" --urls `"$urls`" --environment `"Production`" --WindowsService:ServiceName `"$ServiceName`""
    } else {
        $dotnetPath = (Get-Command dotnet).Source
        $binaryPath = "`"$dotnetPath`" `"$dllPath`" --urls `"$urls`" --environment `"Production`" --WindowsService:ServiceName `"$ServiceName`""
    }

    Write-Host "Registering Windows service '$ServiceName'..." -ForegroundColor Cyan
    New-Service `
        -Name $ServiceName `
        -BinaryPathName $binaryPath `
        -DisplayName $DisplayName `
        -Description $Description `
        -StartupType Automatic | Out-Null
    $serviceCreated = $true

    & sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null

    if ($NoStart) {
        Write-Host "Service '$ServiceName' installed. Start it with: Start-Service '$ServiceName'" -ForegroundColor Green
    } else {
        Write-Host "Starting service '$ServiceName'..." -ForegroundColor Cyan
        Start-Service -Name $ServiceName
        $service = Get-Service -Name $ServiceName
        $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
        Start-Sleep -Seconds 2

        $service.Refresh()
        if ($service.Status -ne 'Running') {
            throw "Service '$ServiceName' did not stay running (status: $($service.Status)). Check the Windows Event Viewer for details."
        }

        Write-Host "Service '$ServiceName' is running." -ForegroundColor Green
        Write-Host "Open $urls" -ForegroundColor Green

        if ($ListenAddress -in @('localhost', '127.0.0.1', '0.0.0.0', '*', '+')) {
            try {
                $response = Invoke-WebRequest -Uri "http://localhost:${Port}/" -UseBasicParsing -TimeoutSec 15
                if ($response.StatusCode -eq 200) {
                    Write-Host "UI check passed (HTTP 200)." -ForegroundColor Green
                } else {
                    Write-Warning "UI check returned HTTP $($response.StatusCode)."
                }
            } catch {
                Write-Warning "Service started, but the UI check failed: $($_.Exception.Message)"
            }
        }
    }
}
catch {
    if ($serviceCreated -and -not $NoStart) {
        $started = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($started -and $started.Status -ne 'Stopped') {
            Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
        }
    }
    Write-Error $_.Exception.Message
    exit 1
}
finally {
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
