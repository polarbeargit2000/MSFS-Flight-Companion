# Run from the repo root:
#   powershell -ExecutionPolicy Bypass -File .\install-shortcut.ps1
# Publishes the app into $OutDir and creates "Flight Companion" shortcuts on the Desktop and in the Start menu.
# Re-run it after any code update to refresh the published copy.
param([string]$OutDir = "D:\Dev\MSFSFlightCompanion-Export")
$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
$out  = $OutDir

dotnet publish "$repo\src\FlightCompanion.Desktop\FlightCompanion.Desktop.csproj" -c Release -o $out
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

# Make sure the SimConnect libraries sit next to the exe.
foreach ($f in "SimConnect.dll", "Microsoft.FlightSimulator.SimConnect.dll") {
    if (-not (Test-Path (Join-Path $out $f))) { Copy-Item (Join-Path $repo "libs\$f") $out }
}

$exe = Join-Path $out "FlightCompanion.Desktop.exe"
if (-not (Test-Path $exe)) { throw "Not found: $exe" }

$shell = New-Object -ComObject WScript.Shell
foreach ($dir in @([Environment]::GetFolderPath("Desktop"), [Environment]::GetFolderPath("Programs"))) {
    $lnk = $shell.CreateShortcut((Join-Path $dir "Flight Companion.lnk"))
    $lnk.TargetPath       = $exe
    $lnk.WorkingDirectory = $out
    $lnk.Description      = "MSFS AI Flight Companion"
    $lnk.Save()
    Write-Host "Shortcut created in $dir"
}

Write-Host "`nDone. Double-click 'Flight Companion' on your Desktop or search for it in the Start menu."
