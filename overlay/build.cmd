@echo off
rem Builds overlay\bin\LegionOverlay.exe, the small game overlay that Sunyx starts.
rem It uses the C# compiler that is part of Windows (.NET Framework 4), so nothing has to be installed.
rem native\build.cmd runs this first and builds the result into the app.
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The C# compiler that ships with Windows was not found: %CSC%
  exit /b 1
)
if not exist bin mkdir bin

rem x64 only: it loads NVIDIA's 64-bit library and reads 64-bit Windows structures.
rem Same icon as the app itself.
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /out:bin\LegionOverlay.exe /win32icon:..\native\Assets\app.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll LegionOverlay.cs
if errorlevel 1 exit /b 1
exit /b 0
