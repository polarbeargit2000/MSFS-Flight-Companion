@echo off
cd /d "%~dp0"
dotnet build
echo.
if errorlevel 1 (echo BUILD FAILED) else (echo BUILD OK)
pause
