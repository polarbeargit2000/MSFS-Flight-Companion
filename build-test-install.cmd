@echo off
cd /d "%~dp0"
tasklist /fi "imagename eq FlightCompanion.Desktop.exe" | find /i "FlightCompanion" >nul && (echo Close the Flight Companion app first, then run this again. & pause & exit /b 1)
dotnet build || goto :fail
dotnet test || goto :fail
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-shortcut.ps1" || goto :fail
echo.
echo ALL DONE: build, test and install succeeded.
pause
exit /b 0
:fail
echo.
echo STOPPED: a step failed. See the messages above.
pause
exit /b 1
