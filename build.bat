@echo off
REM Builds Swiftlet Browser into the "publish" folder. Needs the .NET SDK (8 or newer):
REM   winget install Microsoft.DotNet.SDK.8
cd /d "%~dp0"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
echo Restoring packages from nuget.org...
dotnet restore Swiftlet.csproj --configfile nuget.config
if errorlevel 1 goto fail
dotnet publish Swiftlet.csproj -c Release -o publish --no-restore
if errorlevel 1 goto fail
echo.
echo Done. Run publish\Swiftlet.exe
pause
exit /b 0

:fail
echo.
echo Build failed. If it says "Unable to resolve" or "Unable to load the service index",
echo this PC can't reach https://api.nuget.org - check internet / proxy / firewall.
pause
exit /b 1
