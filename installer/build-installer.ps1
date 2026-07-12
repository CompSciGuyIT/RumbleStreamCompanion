# build-installer.ps1
# Builds the Rumble Stream Companion MSI installer.
#
# Prerequisites:
#   - .NET 10 SDK installed
#   - Run from the solution root directory
#
# Usage:
#   .\installer\build-installer.ps1
#
# Output:
#   installer\bin\Release\en-US\RumbleStreamCompanion-Setup.msi

param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$SolutionRoot = Split-Path -Parent $PSScriptRoot
$InstallerProject = Join-Path $PSScriptRoot "Installer.wixproj"
$MainProject = Join-Path $SolutionRoot "src\RumbleStreamCompanion\RumbleStreamCompanion.csproj"

Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  Rumble Stream Companion MSI Builder"
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

# Step 1: Publish the app as self-contained
Write-Host "[1/3] Publishing self-contained app..." -ForegroundColor Yellow
dotnet publish $MainProject -c $Configuration -r win-x64 --self-contained true -p:PublishReadyToRun=true
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: Publish failed." -ForegroundColor Red
    exit 1
}
Write-Host "      Publish succeeded." -ForegroundColor Green

# Step 2: Verify the publish output exists
$PublishDir = Join-Path $SolutionRoot "src\RumbleStreamCompanion\bin\Release\net10.0\win-x64\publish"
$ExePath = Join-Path $PublishDir "RumbleStreamCompanion.exe"
if (-not (Test-Path $ExePath)) {
    Write-Host "ERROR: Published exe not found at $ExePath" -ForegroundColor Red
    Write-Host "       Check that the publish succeeded and the output path is correct." -ForegroundColor Red
    exit 1
}

$ExeSize = (Get-Item $ExePath).Length / 1MB
Write-Host "      Found RumbleStreamCompanion.exe ($([math]::Round($ExeSize, 1)) MB)" -ForegroundColor Green

# Step 3: Build the MSI
Write-Host ""
Write-Host "[2/3] Building MSI installer..." -ForegroundColor Yellow
dotnet build $InstallerProject -c $Configuration
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: MSI build failed." -ForegroundColor Red
    exit 1
}
Write-Host "      MSI build succeeded." -ForegroundColor Green

# Step 4: Report output
Write-Host ""
Write-Host "[3/3] Locating MSI..." -ForegroundColor Yellow
$MsiDir = Join-Path $PSScriptRoot "bin\$Configuration\en-US"
$MsiFiles = Get-ChildItem -Path $MsiDir -Filter "*.msi" -ErrorAction SilentlyContinue
if ($MsiFiles.Count -eq 0) {
    # Try without locale subfolder
    $MsiDir = Join-Path $PSScriptRoot "bin\$Configuration"
    $MsiFiles = Get-ChildItem -Path $MsiDir -Filter "*.msi" -ErrorAction SilentlyContinue
}

if ($MsiFiles.Count -gt 0) {
    $MsiPath = $MsiFiles[0].FullName
    $MsiSize = $MsiFiles[0].Length / 1MB
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Green
    Write-Host "  MSI ready!" -ForegroundColor Green
    Write-Host "  $MsiPath" -ForegroundColor White
    Write-Host "  Size: $([math]::Round($MsiSize, 1)) MB" -ForegroundColor White
    Write-Host "========================================" -ForegroundColor Green
} else {
    Write-Host "WARNING: Could not locate the MSI file. Check the installer bin\ folder manually." -ForegroundColor Yellow
}

Write-Host ""
