# Run once from the repo root:  powershell -ExecutionPolicy Bypass -File .\setup.ps1
# Copies the two SimConnect SDK files into libs\ (they are gitignored), then builds the solution.
param([string]$SdkRoot = "C:\MSFS 2024 SDK")
$ErrorActionPreference = "Stop"

$managed = Join-Path $SdkRoot "SimConnect SDK\lib\managed\Microsoft.FlightSimulator.SimConnect.dll"
$native  = Join-Path $SdkRoot "SimConnect SDK\lib\SimConnect.dll"
if (-not (Test-Path $managed) -or -not (Test-Path $native)) {
    Write-Error "SimConnect files not found under '$SdkRoot'. Re-run with -SdkRoot '<your MSFS SDK folder>'. Look for Microsoft.FlightSimulator.SimConnect.dll (lib\managed) and SimConnect.dll (lib)."
}
New-Item -ItemType Directory -Force libs | Out-Null
Copy-Item $managed libs -Force
Copy-Item $native libs -Force

dotnet build
Write-Host "`nDone. Start MSFS, then run:  dotnet run --project src/FlightCompanion.Desktop"
