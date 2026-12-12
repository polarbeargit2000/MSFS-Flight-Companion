@echo off
cd /d "%~dp0"
tasklist /fi "imagename eq FlightCompanion.Desktop.exe" | find /i "FlightCompanion" >nul && (echo Close the Flight Companion app first, then run this again. & pause & exit /b 1)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-shortcut.ps1"
echo.
if errorlevel 1 (echo INSTALL FAILED) else (echo INSTALL OK)
pause
