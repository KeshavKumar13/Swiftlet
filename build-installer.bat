@echo off
REM Builds publish\ and then installer\Output\Swiftlet-Setup-<version>.exe
REM Needs: .NET SDK 8+  (winget install Microsoft.DotNet.SDK.8)
REM        Inno Setup 6 (winget install JRSoftware.InnoSetup)
REM Optional: set UPDATE_REPO=yourname/Swiftlet before running, so installed copies get updates from your repo.
cd /d "%~dp0"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" Swiftlet.csproj') do set VERSION=%%v
echo Building Swiftlet %VERSION% ...
dotnet restore Swiftlet.csproj --configfile nuget.config || goto fail
if defined UPDATE_REPO (
  dotnet publish Swiftlet.csproj -c Release -o publish --no-restore -p:UpdateRepo=%UPDATE_REPO% || goto fail
) else (
  dotnet publish Swiftlet.csproj -c Release -o publish --no-restore || goto fail
)
set ISCC="%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist %ISCC% set ISCC="%LocalAppData%\Programs\Inno Setup 6\ISCC.exe"
if not exist %ISCC% (
  echo.
  echo Inno Setup 6 not found. Install it with:  winget install JRSoftware.InnoSetup
  goto fail
)
%ISCC% /DAppVersion=%VERSION% installer\Swiftlet.iss || goto fail
echo.
echo Done: installer\Output\Swiftlet-Setup-%VERSION%.exe
pause
exit /b 0
:fail
echo.
echo Build failed.
pause
exit /b 1
