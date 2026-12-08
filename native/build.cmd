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

rem Remote control from a phone: the Android app goes inside Sunyx Remote, and Sunyx Remote inside Sunyx.
echo Building the phone app...
call "..\phone\build.cmd"
if errorlevel 1 goto :failed
echo Building Sunyx Remote...
"%DOTNET%" publish "..\remote\SunyxRemote.csproj" -c Release -o "..\remote\bin\publish"
if errorlevel 1 goto :failed

echo Building...
"%DOTNET%" publish -c Release -o publish
if errorlevel 1 goto :failed
if not exist "publish\Sunyx.exe" goto :failed

set "DESK="
for /f "usebackq delims=" %%D in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('Desktop')"`) do set "DESK=%%D"
if not defined DESK set "DESK=%USERPROFILE%\Desktop"
set "TARGET=%DESK%\Sunyx.exe"

rem A running copy keeps its exe locked, but Windows still lets the file be moved aside,
rem so the new one can take its place straight away. Moved-aside copies are cleared out on a later run.
del /q "%TEMP%\Sunyx-old-*.exe" >nul 2>&1
if exist "%TARGET%" move /y "%TARGET%" "%TEMP%\Sunyx-old-%RANDOM%.exe" >nul 2>&1
copy /y "publish\Sunyx.exe" "%TARGET%" >nul
if errorlevel 1 goto :copyfailed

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
echo Built publish\Sunyx.exe, but could not copy it to the desktop.

:end
if "%~1"=="" pause
endlocal
