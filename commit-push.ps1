# Stages everything not gitignored, commits, and pushes to origin.
param([string]$Message)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if (-not (git status --porcelain)) { Write-Host "Nothing to commit."; exit 0 }
git status --short
if (-not $Message) {
    $Message = Read-Host "`nCommit message (blank = timestamp)"
    if (-not $Message) { $Message = "Update " + (Get-Date -Format "yyyy-MM-dd HH:mm") }
}

git add -A;                   if ($LASTEXITCODE -ne 0) { throw "git add failed" }
git commit -m $Message;       if ($LASTEXITCODE -ne 0) { throw "git commit failed" }
git push;                     if ($LASTEXITCODE -ne 0) { throw "git push failed" }
Write-Host "`nPushed to GitHub."