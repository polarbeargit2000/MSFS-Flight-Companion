@echo off
cd /d "%~dp0"
dotnet run --project FlightCompanion.ModelHost -c Release
pause
