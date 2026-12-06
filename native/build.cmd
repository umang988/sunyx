@echo off
rem Builds Sunyx (WPF, .NET 10) with its game overlay and puts it on the desktop as "Sunyx.exe".
rem Double-click it, or run it from a terminal. Give it any argument (build.cmd q) to skip the pause at the end.
setlocal
cd /d "%~dp0"

rem The SDK may be installed for this user only (dotnet-install.ps1) or system-wide.
set "DOTNET=%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=dotnet"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1

echo Building the game overlay...
call "..\overlay\build.cmd"
if errorlevel 1 goto :failed

echo Building...
"%DOTNET%" publish -c Release -o publish
if errorlevel 1 goto :failed
if not exist "publish\LegionHub.exe" goto :failed

set "DESK="
for /f "usebackq delims=" %%D in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('Desktop')"`) do set "DESK=%%D"
if not defined DESK set "DESK=%USERPROFILE%\Desktop"
set "TARGET=%DESK%\Sunyx.exe"

rem A running copy keeps its exe locked, but Windows still lets the file be moved aside,
rem so the new one can take its place straight away. Moved-aside copies are cleared out on a later run.
del /q "%TEMP%\LegionHub-old-*.exe" >nul 2>&1
if exist "%TARGET%" move /y "%TARGET%" "%TEMP%\LegionHub-old-%RANDOM%.exe" >nul 2>&1
copy /y "publish\LegionHub.exe" "%TARGET%" >nul
if errorlevel 1 goto :copyfailed
rem The copy from before the Electron app was retired was called "Legion Hub (new).exe".
if exist "%DESK%\Legion Hub (new).exe" move /y "%DESK%\Legion Hub (new).exe" "%TEMP%\LegionHub-old-%RANDOM%.exe" >nul 2>&1
rem Until 2026-12-06 the app was called Legion Hub, and its exe "Legion Hub.exe".
if exist "%DESK%\Legion Hub.exe" move /y "%DESK%\Legion Hub.exe" "%TEMP%\LegionHub-old-%RANDOM%.exe" >nul 2>&1

echo.
echo Done: %TARGET%
echo If it is running, quit it from its tray icon and open it again to get this build.
goto :end

:failed
echo.
echo The build failed. See the messages above.
goto :end

:copyfailed
echo.
echo Built publish\LegionHub.exe, but could not copy it to the desktop.

:end
if "%~1"=="" pause
endlocal
