# Creates shortcuts to the launchers in your dev folder (default D:\Dev).
# Run once from the repo root:
#   powershell -ExecutionPolicy Bypass -File .\make-dev-shortcuts.ps1
# Use -DevDir "<path>" to put them somewhere else.
param([string]$DevDir = "D:\Dev")
$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
New-Item -ItemType Directory -Force $DevDir | Out-Null

$items = @(
    @{ Name = "Flight Companion - Build";              File = "build.cmd" },
    @{ Name = "Flight Companion - Install";            File = "install.cmd" },
    @{ Name = "Flight Companion - Build and Install"; File = "build-install.cmd" }
    @{ Name = "Flight Companion - Commit and Push"; File = "commit-push.cmd" }
)

$shell = New-Object -ComObject WScript.Shell
foreach ($i in $items) {
    $target = Join-Path $repo $i.File
    if (-not (Test-Path $target)) { throw "Missing $target" }
    $lnk = $shell.CreateShortcut((Join-Path $DevDir ($i.Name + ".lnk")))
    $lnk.TargetPath       = $target
    $lnk.WorkingDirectory = $repo
    $lnk.Save()
    Write-Host "Created: $($i.Name)"
}
Write-Host "`nShortcuts are in $DevDir"
